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
    /// <paramref name="allowsRefConditionalBranch"/>: a branch of a ref conditional is not looked for, as in a kernel
    /// that every CPU path writes as it is on stacks; the contexts around the conditional still are.
    /// </remarks>
    public static string? FindUnsupportedContext(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        SplitPointKind kind,
        bool allowsRefConditionalBranch = false)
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
                case AssignmentExpressionSyntax assignment
                    when child == assignment.Right &&
                         assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression) &&
                         IsValueUsed(assignment, semanticModel):
                    return StateMachineOnlyForms.ContextOf(
                        StateMachineOnlyForm.SuspendingCallInUsedCoalesceAssignmentValue);
                // [WHY] The value of a branch is written to a temporary, which cannot be a reference: '? ref a[S()] :'
                // gives CS8373 in the generated C#, and the split pass of the IR has no form for it either. A kernel that
                // is written as it is on stacks keeps the split where it stands (BarrierUsageAnalyzer)
                case ConditionalExpressionSyntax when child is RefExpressionSyntax && !allowsRefConditionalBranch:
                    return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInRefConditionalBranch);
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

    // [WHY] SplitAssignmentBinder writes 't ??= v' out as an if statement, which gives no value. The value is not used
    // by a statement, a for initializer or incrementor, and the expression body of a function that returns nothing
    private static bool IsValueUsed(AssignmentExpressionSyntax assignment, SemanticModel model) =>
        assignment.Parent switch
        {
            ExpressionStatementSyntax => false,
            ForStatementSyntax loop => loop.Condition == assignment,
            ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax method } =>
                model.GetDeclaredSymbol<IMethodSymbol>(method) is not { ReturnsVoid: true },
            AnonymousFunctionExpressionSyntax lambda =>
                model.GetSymbol(lambda) is not IMethodSymbol { ReturnsVoid: true },
            _ => true
        };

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
    /// the block: one declared before it, or any one when the block is a nested block, whose statements the lowering
    /// moves into the enclosing block (<c>BranchRewriter</c>, <c>LoopRewriter</c>) so that its scope would end there.
    /// </summary>
    public static bool IsInUsingDeclarationScope(BlockSyntax block, SyntaxNode barrier)
    {
        var isNested = block.Parent is BlockSyntax;
        return block.Statements
            .AsStackEnumerable()
            .Any((barrier, isNested), static (statement, state) =>
                UsingTranspiler.IsUsingDeclaration(statement) &&
                !statement.Span.Contains(state.barrier.Span) &&
                (state.isNested || statement.SpanStart < state.barrier.SpanStart));
    }
}
