namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Decides where a call that splits the CPU state machine may stand, and provides the shared CURI0062 callee texts for
/// a suspending device function and a warp intrinsic.
/// </summary>
internal static class SplitPointPlacement
{
    /// <summary>The CURI0062 callee description for a device function that reaches a barrier or warp shuffle.</summary>
    public const string SuspendingDeviceFunctionCallee =
        "is a device function that reaches Gpu.SyncThreads() or a warp shuffle";

    /// <summary>The CURI0062 callee description for <c>Gpu.SyncGrid</c>.</summary>
    public const string GridBarrierCallee = "is a grid barrier";

    /// <summary>The CURI0062 callee description for a struct member that waits (SuspendingStructMembers).</summary>
    public const string SuspendingStructMemberCallee = "is a struct member that waits at Gpu.SyncThreads()";

    private const string BlockBarrierCallee = "is a block barrier";

    private const string WarpShuffleCallee = "is a warp shuffle";

    private const string WarpVoteCallee = "is a warp vote or reduction";

    private const string WarpBarrierCallee = "is a warp barrier";

    private const string WarpActiveMaskCallee = "returns the lanes of the warp that reach it together";

    /// <summary>The CURI0062 callee description for a warp intrinsic that splits the state machine.</summary>
    public static string GetWarpCallee(WarpShuffleKind kind) =>
        kind switch
        {
            WarpShuffleKind.SyncWarp => WarpBarrierCallee,
            WarpShuffleKind.ActiveMask => WarpActiveMaskCallee,
            _ when IsVoteOrReduction(kind) => WarpVoteCallee,
            _ => WarpShuffleCallee
        };

    /// <summary>The CURI0062 callee description for a split point of a lowered body, by its annotations.</summary>
    public static string DescribeCallee(InvocationExpressionSyntax splitPoint) =>
        BarrierHelper.IsSuspendingCall(splitPoint) ? SuspendingDeviceFunctionCallee
        : BarrierHelper.IsReconvergence(splitPoint) ? WarpActiveMaskCallee
        : BarrierHelper.TryGetWarpShuffle(splitPoint, out var kind) ? GetWarpCallee(kind)
        : BarrierHelper.IsGridBarrier(splitPoint) ? GridBarrierCallee
        : BlockBarrierCallee;

    private static bool IsVoteOrReduction(WarpShuffleKind kind) =>
        kind is WarpShuffleKind.Ballot or WarpShuffleKind.All or WarpShuffleKind.Any or WarpShuffleKind.ReduceAdd
            or WarpShuffleKind.ReduceMin or WarpShuffleKind.ReduceMax or WarpShuffleKind.ReduceAnd
            or WarpShuffleKind.ReduceOr or WarpShuffleKind.ReduceXor;

    /// <summary>
    /// Returns the unsupported-context fragment for <paramref name="invocation"/> when it stands in a context that the
    /// CPU state machine does not split, or <see langword="null"/> when it may split there.
    /// </summary>
    /// <remarks>
    /// <paramref name="kind"/>: a <c>Gpu.GridStrideLoop</c> body is allowed for a warp shuffle, which the CPU lowering
    /// turns into a loop (#1091). A <c>using</c> or <c>fixed</c> statement and the scope of a <c>using</c> declaration
    /// are reported for a warp shuffle and a grid barrier: the CPU lowering does not flatten them, so the call would
    /// not split there (#1172); a call that suspends there is CURI0003 / CURI0043 (<c>BarrierDivergenceChecks</c>). A
    /// grid barrier in a lambda or a local function is CURI0037 in every dialect, so it is not reported here again.
    /// </remarks>
    public static string? FindUnsupportedContext(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        SplitPointKind kind)
    {
        var isWarpShuffle = kind == SplitPointKind.WarpShuffle;
        var isScopeReported = kind != SplitPointKind.SuspendingCall;
        if (kind == SplitPointKind.GridBarrier && IsInFunctionOfItsOwn(invocation, semanticModel))
        {
            return null;
        }

        SyntaxNode child = invocation;
        for (var ancestor = invocation.Parent;
             ancestor is not (null or MemberDeclarationSyntax);
             child = ancestor, ancestor = ancestor.Parent)
        {
            switch (ancestor)
            {
                // The transpiler inlines the body (CUDA), and the lowering inlines a SyncGrid body and turns ForUnroll,
                // and a GridStrideLoop whose body holds a warp shuffle, into a loop (CPU dialects, managed)
                case AnonymousFunctionExpressionSyntax when IsInlinedMacroBody(ancestor, semanticModel):
                    break;
                case AnonymousFunctionExpressionSyntax when isWarpShuffle &&
                    GpuMacroClassifier.ClassifyBody(ancestor, semanticModel).Kind == GpuMacroKind.GridStrideLoop:
                    break;
                case AnonymousFunctionExpressionSyntax:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInLambda);
                case LocalFunctionStatementSyntax:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInLocalFunction);
                case SwitchExpressionArmSyntax:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInSwitchExpressionArm);
                case WhenClauseSyntax:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInWhenClause);
                case ConditionalAccessExpressionSyntax access when child == access.WhenNotNull:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallAfterNullConditional);
                case BinaryExpressionSyntax binary
                    when child == binary.Right && binary.IsKind(SyntaxKind.CoalesceExpression):
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInCoalesceRightOperand);
                case UsingStatementSyntax usingStatement when isScopeReported && child == usingStatement.Statement:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInUsingStatement);
                case FixedStatementSyntax fixedStatement when isScopeReported && child == fixedStatement.Statement:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInFixedStatement);
                case BlockSyntax block when isScopeReported && IsInUsingDeclarationScope(block, invocation):
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInUsingDeclarationScope);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the analyzer already reports the split point <paramref name="splitPoint"/> of a lowered body where it
    /// stands in the user's source: CURI0062 by <see cref="FindUnsupportedContext"/>, or CURI0003 / CURI0043 for a block
    /// barrier or a call that suspends in a scope that the lowering does not flatten (<see cref="IsUsingScope"/>).
    /// </summary>
    /// <param name="splitPoint">The split point, with its annotations.</param>
    /// <param name="semanticModel">The semantic model of the method.</param>
    /// <returns>
    /// <see langword="false"/> also for a call that the lowering made, which has no call in the source to report.
    /// </returns>
    public static bool IsReportedInSource(InvocationExpressionSyntax splitPoint, SemanticModel semanticModel)
    {
        if (BarrierHelper.IsReconvergence(splitPoint) ||
            semanticModel.GetCompilationNode(splitPoint) is not InvocationExpressionSyntax written)
        {
            return false;
        }

        var model = semanticModel.Compilation.GetCachedSemanticModel(written.SyntaxTree);
        if (!BarrierHelper.IsSuspendingCall(splitPoint))
        {
            if (BarrierHelper.TryGetWarpShuffle(splitPoint, out _))
            {
                return FindUnsupportedContext(written, model, SplitPointKind.WarpShuffle) != null;
            }

            if (BarrierHelper.IsGridBarrier(splitPoint))
            {
                return FindUnsupportedContext(written, model, SplitPointKind.GridBarrier) != null;
            }
        }

        return FindUnsupportedContext(written, model, SplitPointKind.SuspendingCall) != null ||
               IsInUnflattenedScope(written);
    }

    private static bool IsInUnflattenedScope(InvocationExpressionSyntax barrier)
    {
        for (var ancestor = barrier.Parent;
             ancestor is not (null or MemberDeclarationSyntax);
             ancestor = ancestor.Parent)
        {
            if (ancestor is FixedStatementSyntax || IsUsingScope(ancestor, barrier))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="ancestor"/> of <paramref name="barrier"/> is a <c>using</c> statement whose body holds
    /// it, or a block with a <c>using</c> declaration whose scope holds it (<see cref="IsInUsingDeclarationScope"/>).
    /// The resources of a <c>using</c> statement are not in its scope (<see cref="UsingSplitDecision.IsInResources"/>).
    /// </summary>
    public static bool IsUsingScope(SyntaxNode ancestor, SyntaxNode barrier) =>
        (ancestor is UsingStatementSyntax @using && @using.Statement.Span.Contains(barrier.Span)) ||
        (ancestor is BlockSyntax block && IsInUsingDeclarationScope(block, barrier));

    // Whether a local function, or a lambda that is not the inlined body of a macro, holds node
    private static bool IsInFunctionOfItsOwn(SyntaxNode node, SemanticModel semanticModel)
    {
        for (var ancestor = node.Parent;
             ancestor is not (null or MemberDeclarationSyntax);
             ancestor = ancestor.Parent)
        {
            if (ancestor is LocalFunctionStatementSyntax ||
                (ancestor is AnonymousFunctionExpressionSyntax && !IsInlinedMacroBody(ancestor, semanticModel)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The body lambda of a <c>Gpu.ForUnroll</c> or <c>Gpu.SyncGrid(body)</c>, however the call is spelled (#503).
    /// </summary>
    public static bool IsInlinedMacroBody(SyntaxNode lambda, SemanticModel semanticModel) =>
        GpuMacroClassifier.ClassifyBody(lambda, semanticModel).Kind is GpuMacroKind.ForUnroll or GpuMacroKind.SyncGrid;

    /// <summary>
    /// Whether <paramref name="barrier"/> in <paramref name="block"/> is in the scope of a <c>using</c> declaration of
    /// the block: one declared before it. For one declared after it, the lowering keeps the scope
    /// (<see cref="UsingDeclarationScopes"/>).
    /// </summary>
    public static bool IsInUsingDeclarationScope(BlockSyntax block, SyntaxNode barrier) =>
        block.Statements
            .AsStackEnumerable()
            .Any(barrier, static (statement, barrier) =>
                UsingTranspiler.IsUsingDeclaration(statement) &&
                !statement.Span.Contains(barrier.Span) &&
                statement.SpanStart < barrier.SpanStart);
}
