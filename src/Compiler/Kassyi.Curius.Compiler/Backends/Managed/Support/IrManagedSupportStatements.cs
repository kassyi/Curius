using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Compiler.Backends.Managed.Support;

/// <summary>The rows of the managed writer for the statements.</summary>
internal static class IrManagedSupportStatements
{
    /// <summary>
    /// Whether <paramref name="node"/> is a statement and, when it is, whether the managed writer spells it as the
    /// syntax route writes it; the children are counted on their own.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, ManagedBodyProfile profile, out IrSupport support)
    {
        IrSupport? row = node switch
        {
            // A synthesized block holds the declarators of one embedded statement, which C# rejects (CS1023)
            IrBlock { Source.Synthesized: true } => IrSupport.Unspelled("Synthesized"),
            IrBlock => IrSupport.Spelled("Block"),
            IrIf => IrSupport.Spelled("If"),
            IrWhile => IrSupport.Spelled("While"),
            IrExpressionStatement => IrSupport.Spelled("ExpressionStatement"),
            // return ref e; the writer has no form for a returned location yet
            IrReturn { Value.Category: IrCategory.Location or IrCategory.ReadOnlyLocation } =>
                IrSupport.Unspelled("RefReturn"),
            IrReturn => IrSupport.Spelled("Return"),
            IrLocalDeclaration declaration => OfDeclaration(declaration),
            // The scan stops a body with an opaque node before the check
            IrOpaqueStatement => IrSupport.Unspelled("Opaque"),
            _ => null
        };
        support = row.GetValueOrDefault();
        return row.HasValue;
    }

    // In the order: ref, const, scoped, temporary, then var or a named type
    private static IrSupport OfDeclaration(IrLocalDeclaration declaration)
    {
        var variable = declaration.Variable;
        if (variable.RefKind != RefKind.None)
        {
            return IrSupport.Unspelled("Ref");
        }

        if (variable.Symbol is ILocalSymbol { IsConst: true })
        {
            return IrSupport.Unspelled("Const");
        }

        if (variable.Symbol is ILocalSymbol { ScopedKind: not ScopedKind.None })
        {
            return IrSupport.Unspelled("Scoped");
        }

        if (variable.Kind == IrVariableKind.Temporary)
        {
            return IrSupport.Unspelled("Temporary");
        }

        return IrSupport.Spelled(declaration.DeducesType ? "Deduced" : "Named");
    }
}
