namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// Validates the barriers of a kernel or of a device function that may suspend: the facade over the checks, which share
/// the state of one run (<see cref="KernelBarrierScan"/>).
/// </summary>
/// <remarks>
/// <para>
/// A call to a device function that reaches a barrier suspends the caller like the barrier itself, so it counts as a
/// barrier for the cross-barrier rules. The divergence rule (CURI0037) counts the block and grid barriers and the calls
/// that reach one, on the control flow graph (<see cref="UniformityAnalysis"/>). The same rules apply to the body of
/// such a device function (<paramref name="isKernel"/> is false), which is lowered into a state machine as well.
/// </para>
/// <para>
/// The checks are classes by responsibility: the constructs checked or collected node by node
/// (<see cref="KernelConstructChecks"/>), where a barrier stands (<see cref="BarrierDivergenceChecks"/>), what must not
/// cross a barrier (<see cref="CrossBarrierChecks"/>), the shape of a device iterator
/// (<see cref="DeviceIteratorChecks"/>) and the jumps that the CPU state machine cannot lower
/// (<see cref="ReconvergenceJumpChecks"/>); CURI0121 is the generator's alone (<see cref="ChainedLabelJumpChecks"/>).
/// The <c>ISyntaxValidationRule&lt;T&gt;</c> registry is not used for the prohibitions: it runs on kernels only, while
/// this validator also runs on device functions that suspend.
/// </para>
/// </remarks>
internal readonly ref struct KernelBarrierValidator(
    SyntaxNodeAnalysisContext context,
    MethodDeclarationSyntax methodDecl,
    SemanticModel semanticModel,
    bool isKernel,
    MethodFlowGraph flow)
{
    private readonly KernelBarrierScan _scan = new(context, methodDecl, semanticModel, isKernel, flow);

    public void Analyze()
    {
        // 1. The header: async (CURI0046) and the shape of a device iterator
        KernelConstructChecks.ValidateKernelHeader(_scan);
        if (methodDecl.Body == null && methodDecl.ExpressionBody == null)
        {
            return;
        }

        // 2. One pass over the body: the prohibitions reported on the spot, and what the later checks need
        ScanKernelBody();

        // 3. Locals live across a point where the state machine splits (CURI0039, CURI0041, CURI0072), on the control flow
        // graph: every split point counts, also a grid sync or a warp shuffle that the barrier list leaves out
        CrossBarrierChecks.ValidateCrossBarrierLocals(_scan);

        // 4. Jumps entering the middle of a reconvergence region (CURI0120) in methods reaching Warp.ActiveMask();
        // must run before the barrier early return because Warp.ActiveMask() and warp shuffles are not in
        // _scan.Barriers
        ReconvergenceJumpChecks.Validate(_scan);

        // 5. Barriers that only some of the threads reach (CURI0037), on the control flow graph
        BarrierDivergenceChecks.ValidateDivergentBarriers(_scan);
        if (_scan.Barriers.Count == 0)
        {
            return;
        }

        // 6. The rules about barriers in local functions (CURI0045) and jumps across them (CURI0040)
        CrossBarrierChecks.ValidateRecursiveLocalFunctions(_scan);
        CrossBarrierChecks.ValidateCrossBarrierGotos(_scan);
    }

    /// <summary>
    /// Visits every node of the body once: the syntax-only prohibitions are reported where they are found, and the
    /// barriers, jumps, labels and tracked locals are collected for the later checks. A call that C# removes and its
    /// arguments never run, so they hold no barrier (<see cref="RemovedCalls"/>).
    /// </summary>
    private void ScanKernelBody()
    {
        foreach (var node in RemovedCalls.DescendantNodesThatRun(methodDecl, semanticModel))
        {
            switch (node)
            {
                case LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax:
                    KernelConstructChecks.CheckIteratorFunction(_scan, node); break;
                case AwaitExpressionSyntax or YieldStatementSyntax or LockStatementSyntax or TryStatementSyntax:
                    KernelConstructChecks.CheckProhibitedConstruct(_scan, node); break;
                case LocalDeclarationStatementSyntax declaration:
                    KernelConstructChecks.CheckIteratorSharedMemory(_scan, declaration); break;
                // goto case and goto default jump within a switch, never to a label
                case GotoStatementSyntax jump when jump.IsKind(SyntaxKind.GotoStatement): _scan.Gotos.Add(jump); break;
                case GotoStatementSyntax jump when jump.IsKind(SyntaxKind.GotoCaseStatement, SyntaxKind.GotoDefaultStatement):
                    _scan.HasSwitchJump = true;
                    break;
                case LabeledStatementSyntax label: _scan.Labels.Add(label); break;
                case VariableDeclaratorSyntax declarator:
                    KernelConstructChecks.InspectLocalVariableDeclarator(_scan, declarator); break;
                case InvocationExpressionSyntax invocation: KernelConstructChecks.InspectInvocation(_scan, invocation); break;
            }
        }

        var body = (SyntaxNode?)methodDecl.Body ?? methodDecl.ExpressionBody;
        if (body != null)
        {
            InspectDirectCallees(body);
        }
    }

    private void InspectDirectCallees(SyntaxNode body)
    {
        var compilation = semanticModel.Compilation;
        foreach (var (callee, site) in DirectCallees.Of([body], TypeArgumentMap.None, compilation))
        {
            if (DirectCallees.IsMethodGroupSite(site, callee, semanticModel))
            {
                continue;
            }

            if (site is InvocationExpressionSyntax invocation &&
                semanticModel.GetSymbol(invocation) is IMethodSymbol invoked &&
                callee.IsEqualTo(invoked.GetConstructedReducedFrom() ?? invoked))
            {
                continue;
            }

            if (!SuspensionAnalysis.IsSuspendingFunction(callee, compilation))
            {
                continue;
            }

            _scan.HasSplitPoint = true;
            if (!SuspensionAnalysis.ReachesBlockBarrier(callee, compilation))
            {
                continue;
            }

            var scope = SuspensionAnalysis.GetBarrierScope(callee, compilation);
            var existingIndex = FindSyncPointIndex(site);
            if (existingIndex >= 0)
            {
                if (_scan.SyncPoints[existingIndex].Scope != SyncScope.Grid && scope == SyncScope.Grid)
                {
                    _scan.SyncPoints[existingIndex] = (site, SyncScope.Grid, IsCall: true);
                }

                continue;
            }

            _scan.SyncPoints.Add((site, scope, IsCall: true));
            _scan.RecordSyncPointName(site, callee);
            BarrierDivergenceChecks.InspectBarrierAncestors(_scan, site);
        }
    }

    private int FindSyncPointIndex(SyntaxNode site)
    {
        for (var i = 0; i < _scan.SyncPoints.Count; i++)
        {
            if (_scan.SyncPoints[i].Barrier == site)
            {
                return i;
            }
        }

        return -1;
    }
}
