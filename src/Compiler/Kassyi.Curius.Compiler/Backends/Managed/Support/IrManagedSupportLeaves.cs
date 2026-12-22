using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Managed.Support;

/// <summary>The rows of the managed writer for the leaves: constants and variables.</summary>
internal static class IrManagedSupportLeaves
{
    /// <summary>
    /// Whether <paramref name="node"/> is a leaf and, when it is, whether the managed writer spells it as the syntax
    /// route writes it.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, ManagedBodyProfile profile, out IrSupport support)
    {
        IrSupport? row = node switch
        {
            // The syntax route keeps e!; dropping it could add nullable warnings to the generated file
            IrConstant { SpellingHasNullForgiving: true } or IrVariableReference { SpellingHasNullForgiving: true } =>
                IrSupport.Unspelled("NullForgiving"),
            IrConstant constant => OfConstant(constant),
            IrVariableReference reference => OfReference(reference),
            IrDefaultValue => IrSupport.Unspelled("Default"),
            IrDiscard => IrSupport.Unspelled("Discard"),
            IrRuntimeCall => IrSupport.Unspelled("NotInBody"),
            IrOpaqueExpression => IrSupport.Unspelled("Opaque"),
            _ => null
        };
        support = row.GetValueOrDefault();
        return row.HasValue;
    }

    private static IrSupport OfConstant(IrConstant constant) => constant switch
    {
        // null, default, default(T) and (T)null are one constant; the syntax route keeps the shape written
        { Value: null } => IrSupport.Unspelled("Null"),
        { LiteralText: not null } => IrSupport.Spelled("Literal"),
        // A const local or field, which the syntax route writes as its (qualified) name
        { Origin: not null } => IrSupport.Unspelled("Named"),
        // default, sizeof(T) or nameof(x): the syntax route keeps the form written, the IR holds only the value
        _ => IrSupport.Unspelled("Unwritten")
    };

    private static IrSupport OfReference(IrVariableReference reference)
    {
        var variable = reference.Variable;
        if (variable.Kind == IrVariableKind.This)
        {
            return IrSupport.Unspelled("This");
        }

        if (reference.IsDeclaration)
        {
            return IrSupport.Unspelled("Declaration");
        }

        // The syntax route wraps a variable held by reference in a race read or write
        if (variable.RefKind != RefKind.None)
        {
            return IrSupport.Unspelled("ByReference");
        }

        return variable.Kind switch
        {
            IrVariableKind.Local => IrSupport.Spelled("Local"),
            IrVariableKind.Parameter => IrSupport.Spelled("Parameter"),
            IrVariableKind.Temporary => IrSupport.Unspelled("Temporary"),
            _ => throw new InvalidOperationException("A variable is a local, a parameter, this or a temporary.")
        };
    }
}
