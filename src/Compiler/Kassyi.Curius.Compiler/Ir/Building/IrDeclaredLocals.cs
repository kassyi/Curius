namespace Kassyi.Curius.Compiler.Ir.Building;

/// <summary>The locals a piece of syntax declares: <c>out var x</c>, a pattern designation, a declarator.</summary>
internal static class IrDeclaredLocals
{
    /// <summary>
    /// Whether <paramref name="syntax"/> declares a local or holds a lambda or local function, whose locals the caller
    /// cannot see.
    /// </summary>
    public static bool DeclaresAny(SyntaxNode syntax) =>
        syntax.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(IsDeclaringOrOpaque);

    /// <summary>
    /// Whether every local <paramref name="syntax"/> declares is in <paramref name="locals"/>; false when it holds a
    /// lambda or a local function.
    /// </summary>
    public static bool AllIn(SyntaxNode syntax, ImmutableArray<ILocalSymbol> locals, Compilation compilation)
    {
        var model = compilation.GetCachedSemanticModel(syntax.SyntaxTree);
        return syntax.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Where(IsDeclaringOrOpaque)
            .All((model, locals), static (node, state) => DeclaresOneOf(node, state.locals, state.model));
    }

    private static bool DeclaresOneOf(SyntaxNode node, ImmutableArray<ILocalSymbol> locals, SemanticModel model) =>
        node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax) &&
        model.GetDeclaredSymbol(node) is ILocalSymbol local &&
        locals.Contains(local, SymbolEqualityComparer.Default);

    private static bool IsDeclaringOrOpaque(SyntaxNode node) =>
        node is SingleVariableDesignationSyntax or VariableDeclaratorSyntax or AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax;
}
