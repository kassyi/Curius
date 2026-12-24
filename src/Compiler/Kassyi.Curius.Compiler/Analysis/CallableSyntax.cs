namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>Questions about the callables of a body that need only its syntax.</summary>
/// <remarks>
/// [WHY] The suspension analysis, which the IR and the semantic layers reach, asks them too: this class refers to no type of
/// <c>Lowering/</c> or <c>Transpiler/</c>, so that those layers do not reach one through it.
/// </remarks>
internal static class CallableSyntax
{
    /// <summary>Whether <paramref name="node"/> is a callable written in the body of another one: a lambda, an anonymous
    /// method or a local function.</summary>
    public static bool IsNestedCallable(SyntaxNode node) =>
        node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax;
}
