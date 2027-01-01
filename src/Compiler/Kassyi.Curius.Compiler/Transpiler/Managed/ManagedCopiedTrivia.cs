namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The trivia the managed copy of a body keeps: every comment and every directive except the conditional compilation
/// directives, the region directives and the disabled text, which the copy leaves out.
/// </summary>
internal static class ManagedCopiedTrivia
{
    // [WHY] The copied bodies keep only the active branch of each #if; its directives and the disabled text would be
    // read again in the generated file, under its symbols (which define what a kept [Conditional] call needs,
    // RemovedCalls.GetSymbolsToDefine) and without the #endif or #endregion of a block that ends at a brace the copy
    // leaves out. Other directives (#pragma warning) stay as they were
    /// <summary>
    /// Whether the managed copy leaves <paramref name="trivia"/> out: a conditional compilation or region directive, or
    /// disabled text.
    /// </summary>
    public static bool IsLeftOut(SyntaxTrivia trivia) =>
        trivia.Kind() is SyntaxKind.IfDirectiveTrivia or SyntaxKind.ElifDirectiveTrivia
            or SyntaxKind.ElseDirectiveTrivia or SyntaxKind.EndIfDirectiveTrivia or SyntaxKind.RegionDirectiveTrivia
            or SyntaxKind.EndRegionDirectiveTrivia or SyntaxKind.DisabledTextTrivia;

    /// <summary>
    /// <paramref name="node"/> without the trivia that the managed copy leaves out (<see cref="IsLeftOut"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] The rewriter leaves that trivia out of the tokens it visits, but a node it writes anew (a routed call, an
    /// expanded operator macro) takes the trivia of the user's node, so the trivia is removed once more from the whole
    /// copy. An <c>#endif</c> before a call would otherwise stay in the generated file without its <c>#if</c>.
    /// </remarks>
    public static TNode RemoveLeftOut<TNode>(TNode node)
        where TNode : SyntaxNode
    {
        if (!node.ContainsDirectives)
        {
            return node;
        }

        // A loop: StackLinq does not take a trivia enumerable
        var leftOut = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        foreach (var trivia in node.DescendantTrivia())
        {
            if (IsLeftOut(trivia))
            {
                leftOut.Add(trivia);
            }
        }

        return leftOut.Count == 0 ? node : node.ReplaceTrivia(leftOut.ToImmutable(), static (_, _) => default);
    }

    /// <summary>
    /// <paramref name="node"/> without any directive and without disabled text. Its comments stay.
    /// </summary>
    public static TNode RemoveDirectives<TNode>(TNode node)
        where TNode : SyntaxNode
    {
        if (!node.ContainsDirectives)
        {
            return node;
        }

        // A loop: StackLinq does not take a trivia enumerable
        var removed = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        foreach (var trivia in node.DescendantTrivia())
        {
            if (trivia.IsDirective || IsLeftOut(trivia))
            {
                removed.Add(trivia);
            }
        }

        return node.ReplaceTrivia(removed.ToImmutable(), static (_, _) => default);
    }

    /// <summary>
    /// Whether the body of <paramref name="declaration"/> holds a directive that the managed copy keeps (a
    /// <c>#pragma</c>, a <c>#nullable</c>, ...): in the block or expression body, or before the <c>;</c> of an
    /// expression body.
    /// </summary>
    public static bool HoldsKeptDirective(MethodDeclarationSyntax declaration)
    {
        // A loop: StackLinq does not take a trivia enumerable
        if (declaration.GetBodyNode() is { } body)
        {
            foreach (var trivia in body.DescendantTrivia())
            {
                if (IsKept(trivia))
                {
                    return true;
                }
            }
        }

        foreach (var trivia in declaration.SemicolonToken.LeadingTrivia)
        {
            if (IsKept(trivia))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsKept(SyntaxTrivia trivia) => trivia.IsDirective && !IsLeftOut(trivia);
}
