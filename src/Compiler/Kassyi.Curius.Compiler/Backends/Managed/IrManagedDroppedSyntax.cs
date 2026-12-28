using Kassyi.Curius.Compiler.Ir;

namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>
/// Finds the syntax around the nodes of a body that the IR holds no node for and C# needs written: the overflow context
/// (<c>checked</c>, <c>unchecked</c>) and <c>unsafe</c> blocks. A body that holds one stays on the syntax route.
/// </summary>
internal static class IrManagedDroppedSyntax
{
    /// <summary>The kind of the first such syntax in <paramref name="method"/>, or <see langword="null"/>.</summary>
    public static string? Find(IrMethod method, Compilation compilation)
    {
        var root = SemanticModelExtensions.GetSyntaxTrees(compilation)[method.Source.TreeOrdinal].GetRoot();
        foreach (var node in root.FindNode(method.Source.Span).DescendantNodesAndSelf())
        {
            switch (node)
            {
                case CheckedExpressionSyntax:
                    return "CheckedExpression";
                case CheckedStatementSyntax:
                    return "CheckedStatement";
                case UnsafeStatementSyntax:
                    return "UnsafeStatement";
            }
        }

        return null;
    }
}
