using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Ir;

namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// Finds <c>checked(x)</c> and <c>unchecked(x)</c> in a method: the syntax route writes them as the parenthesized
/// operand, and the IR route does not spell them.
/// </summary>
internal static class CheckedExpressionFinder
{
    /// <summary>Whether the declaration of <paramref name="method"/> holds a checked or unchecked expression.</summary>
    public static bool Contains(IrMethod method, Compilation compilation)
    {
        var trees = SemanticModelExtensions.GetSyntaxTrees(compilation);
        if (method.Source.TreeOrdinal >= trees.Length)
        {
            return false;
        }

        var root = trees[method.Source.TreeOrdinal].GetRoot();
        return root.FindNode(method.Source.Span)
            .DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(static node => node is CheckedExpressionSyntax);
    }
}
