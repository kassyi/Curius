using Microsoft.CodeAnalysis.CSharp;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether a node runs in a checked context (C# spec §12.8.20), for the forms whose <c>IOperation</c> does not say so
/// (a <c>%</c>, a shift compound assignment, an explicit conversion to or from an enum or a nullable, the element
/// conversion of a <c>foreach</c>): Roslyn marks the operators that can throw (<c>+ - * /</c>, unary <c>-</c>, <c>++</c>,
/// <c>--</c>, numeric conversions), not these.
/// </summary>
/// <remarks>
/// The rule is Roslyn's <c>Binder.CheckOverflowAtRuntime</c>: the innermost <c>checked</c> or <c>unchecked</c>
/// expression or statement around the node decides, otherwise the <c>CheckForOverflowUnderflow</c> option of the
/// compilation. The context is lexical: it reaches a lambda or a local function written inside the block, never a
/// method that is only called from it. A node of a lowered tree is looked up in the tree it came from.
/// </remarks>
internal static class OverflowContext
{
    /// <summary>Whether <paramref name="node"/> (of the model's tree, or of a lowered tree mapped to it) is checked.</summary>
    public static bool IsChecked(SemanticModel model, SyntaxNode node) =>
        IsChecked(model.GetOriginalNode(node) ?? node, model.Compilation);

    /// <summary>Whether <paramref name="node"/>, a node of the tree of <paramref name="compilation"/>, is checked.</summary>
    public static bool IsChecked(SyntaxNode node, Compilation compilation)
    {
        // The parent first: for checked(a % b) the node a % b is inside the checked expression, which is not a boundary
        // of its own context
        for (var current = node.Parent; current != null; current = current.Parent)
        {
            switch (current)
            {
                case CheckedExpressionSyntax expression:
                    return expression.IsKind(SyntaxKind.CheckedExpression);
                case CheckedStatementSyntax statement:
                    return statement.IsKind(SyntaxKind.CheckedStatement);
                case MemberDeclarationSyntax:
                    return IsCheckedByDefault(compilation);
            }
        }

        return IsCheckedByDefault(compilation);
    }

    /// <summary>Whether the compilation is built with <c>CheckForOverflowUnderflow</c>.</summary>
    public static bool IsCheckedByDefault(Compilation compilation) =>
        compilation.Options is CSharpCompilationOptions { CheckOverflow: true };
}
