namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Decides which methods the CPU stack models write from the lowered body of the state machine
/// (<c>AstLoweringPipeline.LowerForStack</c>) instead of from their declaration.
/// </summary>
/// <remarks>
/// [WHY] A method that reaches <c>Warp.ActiveMask()</c> needs the reconvergence regions of the state machine, which are
/// placed on the lowered body (<see cref="NeedsRegions"/>). A method that reaches any other warp collective from inside a
/// loop needs only the pass counters of its loops (<see cref="WarpIterationKeyInserter"/>): the lanes of a warp meet in
/// the same pass of every loop around the collective. Its body keeps the expressions of the source, whose order the
/// stack form writes as C# has it. A method with no loop is written as it is: its collectives are keyed by the loops of
/// its callers alone.
/// </remarks>
internal static class StackBodyRouting
{
    /// <summary>Whether the stack form of <paramref name="method"/> writes the lowered body.</summary>
    public static bool NeedsStackBody(IMethodSymbol method, MethodDeclarationSyntax declaration, Compilation compilation) =>
        NeedsRegions(method, compilation) ||
        (SuspensionAnalysis.ReachesWarpShuffleOnStack(method, compilation) && HoldsLoop(declaration));

    /// <summary>
    /// Whether the stack body of <paramref name="method"/> holds reconvergence regions, and so runs the passes of the state
    /// machine that move a split point out of its expression. Without regions, no expression is rewritten.
    /// </summary>
    public static bool NeedsRegions(IMethodSymbol method, Compilation compilation) =>
        SuspensionAnalysis.ReachesActiveMaskOnStack(method, compilation);

    // A superset of the forms that make a loop: a statement that repeats or jumps, and a call that takes a lambda (a macro
    // such as Gpu.ForUnroll or Gpu.GridStrideLoop writes its body in a loop)
    private static bool HoldsLoop(MethodDeclarationSyntax declaration)
    {
        if (declaration.GetBodyNode() is not { } body)
        {
            return false;
        }

        foreach (var node in body.DescendantNodesAndSelf())
        {
            if (node is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax
                or GotoStatementSyntax or LabeledStatementSyntax or AnonymousFunctionExpressionSyntax
                or LocalFunctionStatementSyntax)
            {
                return true;
            }
        }

        return false;
    }
}
