using Kassyi.Curius.Compiler.Layout;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether a function passes the value of a ref struct parameter on to a suspending function whose own frame cannot keep
/// it, for <see cref="KeptParameters"/>.
/// </summary>
/// <remarks>
/// [WHY] Every resume of such a callee passes the argument again, so the callee sees each change that the variable of the
/// caller got after the call began (<c>Read(c, ref c.Position)</c>). Which of the two frames can keep the value depends
/// on the fields that each function reaches, so that a caller that keeps its own variable says nothing about the callee.
/// A function that takes the variable by reference passes on the same variable and is followed.
/// </remarks>
internal sealed class UnkeptArguments
{
    private readonly Compilation _compilation;
    private readonly HashSet<IParameterSymbol> _visited = new(SymbolEqualityComparer.Default);

    private UnkeptArguments(Compilation compilation)
    {
        _compilation = compilation;
    }

    /// <summary>
    /// Whether the function of <paramref name="parameter"/>, or one that it passes the parameter to by reference, passes
    /// it by value to a suspending function that cannot keep it.
    /// </summary>
    public static bool Exist(IParameterSymbol parameter, Compilation compilation) =>
        new UnkeptArguments(compilation).ExistFor(parameter);

    private bool ExistFor(IParameterSymbol parameter)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol method)
        {
            return true;
        }

        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        var variable = definition.Parameters[parameter.Ordinal];
        if (!_visited.Add(variable))
        {
            return false;
        }

        if (!DeviceFunctionBodies.TryGetOperations(definition, _compilation, out var roots))
        {
            return true;
        }

        foreach (var root in roots)
        {
            foreach (var operation in root.DescendantsAndSelf())
            {
                if (operation is IArgumentOperation { Parameter: { ContainingSymbol: IMethodSymbol callee } target } argument &&
                    Names(argument.Value, variable) &&
                    SuspensionAnalysis.IsSuspendingFunction(callee, _compilation) &&
                    (target.RefKind == RefKind.None
                        ? KeptParameters.LosesValues(target, _compilation, out var kept) &&
                          (kept is null || MayChangeDuringCall(argument, variable, kept))
                        : target.Type.IsRefLikeType && ExistFor(target)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether the call that passes <passed> may change, while its callee runs, a part of the variable that the callee
    // passes again (KeptParameter.PassedAgain): through another argument that refers to the variable, or one evaluated
    // after <passed> that names it. An argument that names the variable is left alone when it is a path of its fields,
    // read by value or passed by reference to a part that the callee keeps (Read(c, ref c.Position)); an argument
    // that does not is left alone unless it may refer to it: by reference through a ref local, or as a ref struct
    // other than a span, which may hold a ref field
    private static bool MayChangeDuringCall(IArgumentOperation passed, IParameterSymbol variable, KeptParameter kept)
    {
        if (passed.Parent is not { } call || call is not (IInvocationOperation or IObjectCreationOperation))
        {
            return true;
        }

        if (call is IInvocationOperation { Instance: { } receiver } && Names(receiver, variable))
        {
            return true;
        }

        var after = false;
        foreach (var child in call.ChildOperations)
        {
            if (child == passed)
            {
                after = true;
                continue;
            }

            if (child is IArgumentOperation { Parameter: { } parameter } other &&
                MayChange(other.Value, parameter.RefKind, variable, kept, after))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MayChange(IOperation value, RefKind refKind, IParameterSymbol variable, KeptParameter kept,
        bool after)
    {
        var byReference = refKind is RefKind.Ref or RefKind.Out;
        if (Names(value, variable))
        {
            if (!TryGetFields(value, variable, out var fields))
            {
                return byReference || after || (value.Type is { } type && MayHoldRefField(type));
            }

            return byReference && !KeptParameters.IsInside(fields, kept.Values);
        }

        if (byReference)
        {
            return value is ILocalReferenceOperation { Local.IsRef: true };
        }

        return value.Type is { } other && MayHoldRefField(other);
    }

    // Whether a value of the type may hold a ref field: a ref struct other than a span with one, or whose fields the
    // compilation does not list
    private static bool MayHoldRefField(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsRefLikeType: true } named || named.IsSpanOrReadOnlySpan() ||
            named.IsSharedMemoryType())
        {
            return false;
        }

        if (named.DeclaringSyntaxReferences.IsEmpty)
        {
            return true;
        }

        foreach (var member in StructAbiMembers.Get(named))
        {
            if (member.StorageField is not { RefKind: RefKind.None } || MayHoldRefField(member.Type))
            {
                return true;
            }
        }

        return false;
    }

    // The fields from <variable> down to <value> when it is a path of them: v, v.A, v.A.B
    private static bool TryGetFields(IOperation value, IParameterSymbol variable, out ImmutableArray<IFieldSymbol> fields)
    {
        var path = ImmutableArray.CreateBuilder<IFieldSymbol>();
        var operation = value;
        while (operation is IFieldReferenceOperation { Field.RefKind: RefKind.None, Instance: { } instance } field)
        {
            path.Insert(0, field.Field);
            operation = instance;
        }

        fields = path.ToImmutable();
        return operation is IParameterReferenceOperation reference &&
               SymbolEqualityComparer.Default.Equals(reference.Parameter, variable);
    }

    private static bool Names(IOperation value, IParameterSymbol variable)
    {
        foreach (var operation in value.DescendantsAndSelf())
        {
            if (ReferenceWrites.IsReferenceTo(operation, variable))
            {
                return true;
            }
        }

        return false;
    }
}
