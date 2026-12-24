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
                        ? KeptParameters.LosesValues(target, _compilation)
                        : target.Type.IsRefLikeType && ExistFor(target)))
                {
                    return true;
                }
            }
        }

        return false;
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
