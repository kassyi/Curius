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
