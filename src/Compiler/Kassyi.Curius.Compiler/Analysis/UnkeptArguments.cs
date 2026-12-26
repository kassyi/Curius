using Kassyi.Curius.Compiler.Layout;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether a function passes the value of a ref struct parameter on to a suspending function whose own frame cannot keep
/// it, while something else may change the variable, for <see cref="KeptParameters"/>.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] Every resume of such a callee passes the argument again, so the callee sees each change that the variable of the
/// caller got after the call began (<c>Read(c, ref c.Position)</c>). Which of the two frames can keep the value depends
/// on the fields that each function reaches, so that a caller that keeps its own variable says nothing about the callee.
/// </para>
/// <para>
/// A function that takes the variable by reference passes on the same variable and is followed, with the parts of it that
/// its callers can change by another name: the ones that another argument of the call refers to, and the ones to which a
/// reference got out of sight (<see cref="ReferenceEscapes"/>).
/// </para>
/// </remarks>
internal sealed class UnkeptArguments
{
    private readonly Compilation _compilation;

    // By variable, the exposed parts it was followed with. [WHY] The same question again adds nothing
    private readonly Dictionary<IParameterSymbol, HashSet<string>> _visited = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<IParameterSymbol, ReferenceEscapes> _escapes = new(SymbolEqualityComparer.Default);

    private UnkeptArguments(Compilation compilation)
    {
        _compilation = compilation;
    }

    /// <summary>
    /// Whether the function of <paramref name="parameter"/>, or one that it passes the parameter to by reference, passes
    /// it by value to a suspending function that cannot keep it and may see a change of it.
    /// </summary>
    public static bool Exist(IParameterSymbol parameter, Compilation compilation) =>
        new UnkeptArguments(compilation).ExistFor(parameter, ImmutableArray<FieldPath>.Empty);

    // <exposed>: the parts of the variable that code outside the function may change while the function runs
    private bool ExistFor(IParameterSymbol parameter, ImmutableArray<FieldPath> exposed)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol method)
        {
            return true;
        }

        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        var variable = definition.Parameters[parameter.Ordinal];
        if (!Visit(variable, exposed))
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
                    MaySeeChange(argument, target, variable, exposed))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool MaySeeChange(IArgumentOperation argument, IParameterSymbol target, IParameterSymbol variable,
        ImmutableArray<FieldPath> exposed)
    {
        if (target.RefKind != RefKind.None)
        {
            return target.Type.IsRefLikeType &&
                   ExistFor(target, Rebase(GetChangeable(argument, variable, exposed), GetPath(argument.Value, variable)));
        }

        if (!KeptParameters.LosesValues(target, _compilation, out var kept))
        {
            return false;
        }

        if (kept is null)
        {
            return true;
        }

        var passed = GetPath(argument.Value, variable);
        foreach (var part in Rebase(GetChangeable(argument, variable, exposed), passed))
        {
            foreach (var again in kept.PassedAgain)
            {
                if (part.Overlaps(GetPath(again)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool Visit(IParameterSymbol variable, ImmutableArray<FieldPath> exposed)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var part in exposed)
        {
            keys.Add(part.Key);
        }

        if (!_visited.TryGetValue(variable, out var questions))
        {
            questions = new HashSet<string>(StringComparer.Ordinal);
            _visited.Add(variable, questions);
        }

        return questions.Add(string.Join("|", keys));
    }

    // The parts of the variable that may change while the callee of <passed> runs, other than by the callee's own name
    // for it: the exposed ones, those with a reference out of sight, and those that the call itself passes
    private ImmutableArray<FieldPath> GetChangeable(IArgumentOperation passed, IParameterSymbol variable,
        ImmutableArray<FieldPath> exposed)
    {
        if (!_escapes.TryGetValue(variable, out var escapes))
        {
            escapes = ReferenceEscapes.Find((IMethodSymbol)variable.ContainingSymbol, variable, _compilation);
            _escapes.Add(variable, escapes);
        }

        var parts = ImmutableArray.CreateBuilder<FieldPath>();
        parts.AddRange(exposed);
        parts.AddRange(escapes.Parts);
        if (passed.Parent is not (IInvocationOperation or IObjectCreationOperation) || passed.Parent is not { } call)
        {
            parts.Add(FieldPath.Unknown);
            return parts.ToImmutable();
        }

        // A by-value argument is read before the arguments after it run
        var byValue = passed.Parameter?.RefKind == RefKind.None;
        var after = false;
        foreach (var child in call.ChildOperations)
        {
            if (child == passed)
            {
                after = byValue;
                continue;
            }

            var isReceiver = child is not IArgumentOperation;
            var value = child is IArgumentOperation other ? other.Value : child;
            var byReference = isReceiver ||
                              child is IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out };
            AddChangedBy(value, byReference, after, variable, escapes, parts);
        }

        return parts.ToImmutable();
    }

    // An argument passed by reference may change the part that it refers to while the callee runs; one evaluated after
    // the value was read changes what it writes
    private static void AddChangedBy(IOperation value, bool byReference, bool after, IParameterSymbol variable,
        ReferenceEscapes escapes, ImmutableArray<FieldPath>.Builder parts)
    {
        foreach (var operation in value.DescendantsAndSelf())
        {
            ImmutableArray<FieldPath> named;
            if (ReferenceWrites.IsReferenceTo(operation, variable))
            {
                named = ImmutableArray.Create(byReference ? GetPath(value, variable) : FieldPath.Unknown);
            }
            else if (operation is not ILocalReferenceOperation { Local: var local } ||
                     !escapes.Aliases.TryGetValue(local, out named))
            {
                continue;
            }

            if (byReference ||
                (after && VariableUses.Follow(operation, static _ => true, out _) != VariableUse.Read))
            {
                parts.AddRange(named);
            }
        }
    }

    // The parts as seen from the part at <start>, without those that lie outside it
    private static ImmutableArray<FieldPath> Rebase(ImmutableArray<FieldPath> parts, in FieldPath start)
    {
        var rebased = ImmutableArray.CreateBuilder<FieldPath>();
        foreach (var part in parts)
        {
            if (part.Overlaps(start))
            {
                rebased.Add(part.From(start));
            }
        }

        return rebased.ToImmutable();
    }

    private static FieldPath GetPath(ImmutableArray<StructAbiMember> members)
    {
        var path = FieldPath.Root;
        foreach (var member in members)
        {
            if (member.StorageField is not { } field)
            {
                return FieldPath.Unknown;
            }

            path = path.Add(field);
        }

        return path;
    }

    // The fields from <variable> down to <value> when it is a path of them: v, v.A, v.A.B
    private static FieldPath GetPath(IOperation value, IParameterSymbol variable)
    {
        var fields = ImmutableArray.CreateBuilder<IFieldSymbol>();
        var operation = value;
        while (operation is IFieldReferenceOperation { Field.RefKind: RefKind.None, Instance: { } instance } field)
        {
            fields.Insert(0, field.Field);
            operation = instance;
        }

        return operation is IParameterReferenceOperation reference &&
               SymbolEqualityComparer.Default.Equals(reference.Parameter, variable)
            ? new FieldPath(fields.ToImmutable(), IsKnown: true)
            : FieldPath.Unknown;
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
