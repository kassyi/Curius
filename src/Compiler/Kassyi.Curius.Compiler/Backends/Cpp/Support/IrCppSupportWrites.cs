using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Cpp.Support;

/// <summary>
/// The rows of the C++ writer for the expressions that write: a simple assignment to a variable, a field, an element
/// of an array or a discard. The target and the value are counted on their own.
/// </summary>
internal static class IrCppSupportWrites
{
    /// <summary>
    /// Whether <paramref name="node"/> is a simple assignment and, when it is, whether the C++ writer spells it.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, CppBodyProfile profile, out IrSupport support)
    {
        if (node is not IrAssignment assignment)
        {
            support = default;
            return false;
        }

        support = OfAssignment(assignment);
        return true;
    }

    private static IrSupport OfAssignment(IrAssignment assignment)
    {
        if (assignment.IsRef)
        {
            return IrSupport.Unspelled("RefAssignment");
        }

        return assignment.Target switch
        {
            IrVariableReference { Variable.RefKind: RefKind.None } => IrSupport.Spelled("Variable"),
            IrVariableReference => IrSupport.Spelled("RefVariable"),
            IrFieldReference => IrSupport.Spelled("Field"),
            IrElementReference => IrSupport.Spelled("Element"),
            IrDiscard => IrSupport.Spelled("Discard"),
            // The setter, or the C++ member a property maps to, is chosen from the accessor decision
            IrPropertyReference => IrSupport.Unspelled("Property"),
            _ => IrSupport.Unspelled("Target")
        };
    }
}
