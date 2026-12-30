using Kassyi.Curius.Compiler.Lowering;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>Where a barrier stands: divergence (CURI0037), <c>fixed</c> (CURI0043), <c>using</c> scopes (CURI0003) and local functions (CURI0045) (<see cref="KernelBarrierValidator"/>).</summary>
internal static class BarrierDivergenceChecks
{
    /// <summary>
    /// Validates the syntactic ancestors of a barrier invocation (CURI0043, CURI0045, and CURI0003 for a barrier in the
    /// scope of a <c>using</c>): rules about where the barrier is written, not about the control flow.
    /// </summary>
    /// <param name="scan">The state of the run.</param>
    /// <param name="barrier">A block barrier, or a call to a device function that reaches a barrier.</param>
    internal static void InspectBarrierAncestors(KernelBarrierScan scan, SyntaxNode barrier)
    {
        for (var ancestor = barrier.Parent; ancestor != null && ancestor != scan.Method; ancestor = ancestor.Parent)
        {
            switch (ancestor)
            {
                // CURI0043: fixed block barrier prohibited
                case FixedStatementSyntax:
                    scan.Context.ReportDiagnostic(
                        CuriusDiagnostics.FixedBlockBarrierProhibited,
                        barrier.GetLocation());
                    break;
                // CURI0003: the state machine would leave the scope of the resource at the barrier and dispose it
                case UsingStatementSyntax usingStatement when usingStatement.Statement.Span.Contains(barrier.Span):
                // [WHY] The lowering splits at invocations only, so a constructor or a property that suspends is left
                case UsingStatementSyntax @using when UsingSplitDecision.IsInResources(@using, barrier.Span) &&
                                                      (barrier is not InvocationExpressionSyntax ||
                                                       scan.IsLeftBySplitPass(@using)):
                case BlockSyntax block when SplitPointPlacement.IsInUsingDeclarationScope(block, barrier):
                    scan.Context.ReportDiagnostic(
                        CuriusDiagnostics.UnsupportedSyntax,
                        barrier.GetLocation(),
                        GpuCodeConstraints.BarrierInUsingScope);
                    break;
                // CURI0045: Queue local function containing barrier for recursion check
                case LocalFunctionStatementSyntax localFunc:
                    {
                        if (!scan.LocalFunctionsWithBarrier.Contains(localFunc))
                        {
                            scan.LocalFunctionsWithBarrier.Add(localFunc);
                        }

                        break;
                    }
            }
        }
    }

    /// <summary>
    /// Reports a barrier, or a call that reaches one, that a thread-variant branch lets only some threads reach while
    /// the others reach another split point (<see cref="BarrierDivergence.Condition"/>): the branch may be in this
    /// method, or in the callee, depending on the arguments or leaving it early (§3.2.4). It is CURI0083, a warning: which
    /// threads take the branch depends on the launch (a block of one thread, or an X width of 1) and on run-time values,
    /// which the compiler does not know, so no divergent branch is certain (semantics charter §3); the barriers that do
    /// diverge are caught at run time. A barrier that the others skip only on their way out of the method
    /// (<see cref="BarrierDivergence.ExitOnly"/>) is not reported here.
    /// A barrier written in a body that the CPU dialects do not split (a lambda other than the bodies of
    /// <c>Gpu.ForUnroll</c> and <c>Gpu.SyncGrid(body)</c>, or a local function) fails in every launch: CURI0037.
    /// </summary>
    internal static void ValidateDivergentBarriers(KernelBarrierScan scan)
    {
        if (scan.SyncPoints.Count == 0)
        {
            return;
        }

        UniformityAnalysis? uniformity = null;

        // CURI0084 in a kernel: each condition that sends threads out before a barrier, with the first barrier it skips
        var exits = new Dictionary<SyntaxNode, (SyntaxNode Barrier, SyncScope Scope)>();
        foreach (var (barrier, scope, isCall) in scan.SyncPoints)
        {
            if (!isCall && IsInUnsplitBody(scan, barrier))
            {
                ReportUnsplitBarrier(scan, barrier);
                continue;
            }

            if (uniformity == null && !scan.Flow.TryGetUniformity(out uniformity))
            {
                return;
            }

            if (GetDivergence(uniformity, barrier, scope, isCall) == BarrierDivergence.Condition)
            {
                ReportDivergentBarrier(scan, barrier, scope);
            }
            else if (scan.IsKernel)
            {
                CollectExits(scan, uniformity, barrier, scope, isCall, exits);
            }
        }

        ReportExits(scan, exits);
    }

    // The divergence of a barrier in this method; for a call, the call site's when it diverges there, or when the
    // method itself says nothing
    private static BarrierDivergence GetDivergence(UniformityAnalysis uniformity, SyntaxNode barrier,
        SyncScope scope, bool isCall)
    {
        var divergence = uniformity.GetBarrierDivergence(barrier, scope);
        if (!isCall || divergence == BarrierDivergence.Condition)
        {
            return divergence;
        }

        var callSite = uniformity.GetCallSiteDivergence(barrier);
        return callSite == BarrierDivergence.Condition || divergence == BarrierDivergence.None ? callSite : divergence;
    }

    // CURI0083: whether the branch diverges depends on the launch or on run-time values
    private static void ReportDivergentBarrier(KernelBarrierScan scan, SyntaxNode barrier,
        SyncScope scope) =>
        scan.Context.ReportDiagnostic(CuriusDiagnostics.LaunchDependentDivergentBarrier, barrier.GetLocation(),
            scan.GetBarrierName(barrier), scope == SyncScope.Grid ? "grid" : "block");

    // CURI0037 for a barrier in a lambda or local function that the state machine does not split
    private static void ReportUnsplitBarrier(KernelBarrierScan scan, SyntaxNode barrier) =>
        scan.Context.ReportDiagnostic(CuriusDiagnostics.DivergentBarrierProhibited, barrier.GetLocation(),
            $"'{scan.GetBarrierName(barrier)}' cannot be called in a lambda or local function other " +
            "than the body of Gpu.ForUnroll or Gpu.SyncGrid(body): the CPU dialects resume a kernel only in " +
            "the statements of its body and of those macro bodies, so the barrier would not wait for the " +
            "other threads there.");

    // An exit-only barrier of a kernel: its exit conditions, or the call whose callee the threads leave early
    private static void CollectExits(KernelBarrierScan scan, UniformityAnalysis uniformity,
        SyntaxNode barrier, SyncScope scope, bool isCall,
        Dictionary<SyntaxNode, (SyntaxNode Barrier, SyncScope Scope)> exits)
    {
        foreach (var branch in uniformity.GetExitBranches(barrier, scope))
        {
            // A case of a switch statement compares with the case value; the switch expression is what diverges
            var condition = branch.FirstAncestorOrSelf<SwitchLabelSyntax>() is
                { Parent: SwitchSectionSyntax { Parent: SwitchStatementSyntax switchStatement } }
                ? switchStatement.Expression
                : branch;
            if (!exits.TryGetValue(condition, out var first) || barrier.SpanStart < first.Barrier.SpanStart)
            {
                exits[condition] = (barrier, scope);
            }
        }

        if (isCall && uniformity.IsExitOnlyCall(barrier))
        {
            var callee = scan.GetBarrierName(barrier);
            scan.Context.ReportDiagnostic(CuriusDiagnostics.BarrierAfterDivergentExit, barrier.GetLocation(),
                $"Some threads leave '{callee}' early", $"a barrier inside '{callee}'", "block");
        }
    }

    // CURI0084 at each exit condition, with the first barrier it skips as the additional location
    private static void ReportExits(KernelBarrierScan scan,
        Dictionary<SyntaxNode, (SyntaxNode Barrier, SyncScope Scope)> exits)
    {
        foreach (var pair in exits)
        {
            var (barrier, scope) = pair.Value;
            scan.Context.ReportDiagnostic(Diagnostic.Create(CuriusDiagnostics.BarrierAfterDivergentExit,
                pair.Key.GetLocation(),
                [barrier.GetLocation()],
                "Where this condition holds, a thread leaves the kernel",
                $"'{scan.GetBarrierName(barrier)}'",
                scope == SyncScope.Grid ? "grid" : "block"));
        }
    }

    // [WHY] The state machine of the CPU dialects splits only the statements of the method and the inlined macro
    // bodies; a barrier in any other lambda or in a local function cannot be resumed (decision 1.5)
    private static bool IsInUnsplitBody(KernelBarrierScan scan, SyntaxNode barrier)
    {
        for (var ancestor = barrier.Parent; ancestor != null && ancestor != scan.Method; ancestor = ancestor.Parent)
        {
            if (ancestor is LocalFunctionStatementSyntax ||
                (ancestor is AnonymousFunctionExpressionSyntax &&
                 !SplitPointPlacement.IsInlinedMacroBody(ancestor, scan.SemanticModel)))
            {
                return true;
            }
        }

        return false;
    }
}
