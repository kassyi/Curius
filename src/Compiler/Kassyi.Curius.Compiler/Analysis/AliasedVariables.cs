namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The locals and parameters of a member that have another name besides their own: their address is taken
/// (<c>&amp;x</c>, also by a fixed-size buffer that becomes a pointer), a <c>ref</c> expression names them
/// (<c>ref int r = ref x;</c>, <c>return ref x;</c>), a call takes them by reference and may hand the reference back,
/// or a lambda or local function captures them (the lambda of a Gpu macro such as <c>Gpu.ForUnroll</c> is expanded in
/// place and captures nothing). A write through the other name changes them, so <see cref="ExpressionEffects"/> treats
/// them as memory.
/// </summary>
/// <remarks>
/// <para>
/// Computed once per member declaration (the outermost one, which holds its lambdas and local functions) and cached for
/// the life of the compilation.
/// </para>
/// <para>
/// [WHY] Not for the life of the syntax tree: what a call does with a reference depends on the body of the function
/// (<see cref="ReferenceHandOffs"/>), which may stand in another file.
/// </para>
/// </remarks>
internal static class AliasedVariables
{
    private static readonly
        ConditionalWeakTable<Compilation, ConcurrentDictionary<SyntaxNode, HashSet<(SyntaxTree Tree, TextSpan Span)>>>
        s_aliased = new();

    // [WHY] Every read of a variable asks, and Roslyn makes a new list of declarations each time it is asked for one
    private static readonly PerCompilationSymbolCache<ISymbol, StrongBox<bool>> s_answers = new();

    /// <summary>
    /// Whether <paramref name="variable"/>, a local or parameter declared in source, has another name.
    /// </summary>
    public static bool Contains(ISymbol variable, Compilation compilation)
    {
        var answers = s_answers.For(compilation);
        return answers.TryGetValue(variable, out var known)
            ? known.Value
            : answers.GetOrAdd(variable, new StrongBox<bool>(Find(variable, compilation))).Value;
    }

    private static bool Find(ISymbol variable, Compilation compilation)
    {
        if (GetDeclaration(variable) is not { } reference ||
            !compilation.ContainsSyntaxTree(reference.SyntaxTree))
        {
            return false;
        }

        // A parameter that a type declares, not a member: a member reads a parameter of the primary constructor from a
        // field of its struct, which this and the other members reach as well
        if (GetOutermostMember(reference.GetSyntax()) is not { } member)
        {
            return true;
        }

        // A parameter passed by reference is memory by itself: the callers ask for the names of a variable
        return variable is not IParameterSymbol { RefKind: not RefKind.None } &&
               s_aliased.GetValue(compilation, static _ => new())
                   .GetOrAdd(member, m => Collect(m, compilation))
                   .Contains((reference.SyntaxTree, reference.Span));
    }

    // The outermost member that holds node. A top-level statement (GlobalStatementSyntax) counts as its own member;
    // device code never consists of top-level statements, so they are not followed further.
    internal static SyntaxNode? GetOutermostMember(SyntaxNode node)
    {
        SyntaxNode? member = null;
        for (var current = node; current != null; current = current.Parent)
        {
            if (current is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax
                and not BaseNamespaceDeclarationSyntax)
            {
                member = current;
            }
        }

        return member;
    }

    private static HashSet<(SyntaxTree Tree, TextSpan Span)> Collect(SyntaxNode member, Compilation compilation)
    {
        var walk = new AliasWalk(compilation);
        walk.Visit(member);
        return walk.Names;
    }

    // The declaration of variable, or for the value parameter of a setter, which has none, its accessor
    internal static SyntaxReference? GetDeclaration(ISymbol variable) =>
        variable.DeclaringSyntaxReferences is [var declaration, ..]
            ? declaration
            : variable is IParameterSymbol { ContainingSymbol.DeclaringSyntaxReferences: [var accessor, ..] }
                ? accessor
                : null;
}
