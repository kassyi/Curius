namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Calls;

/// <summary>
/// Records CURI0062 when the body of a struct member that the transpiler writes (a constructor and the member
/// initializers it runs, a property accessor, a conversion or truth operator, <c>Dispose</c>, a sort comparison member)
/// calls a <c>[GpuDeviceFunction]</c> that reaches a barrier or warp shuffle, or a warp intrinsic that splits the state
/// machine (a warp shuffle, vote or reduction, <c>Gpu.SyncWarp</c>, <c>Warp.ActiveMask()</c>) or <c>Gpu.SyncGrid</c>.
/// </summary>
/// <remarks>
/// [WHY] Only kernel and device function bodies are lowered into the CPU state machine; a struct member is written as a
/// plain function, so a suspending call could not suspend and its frame would be missing (the native build failed with
/// an MSVC error, #1119), and a warp intrinsic would not be a split point, so each lane would read the value before the
/// other lanes wrote theirs. The check sits where the body is written, not in the analyzer, so that only the members
/// that device code runs are reported: a struct that no device code uses, and a member that only the host calls (a
/// truth operator without an operator macro, a <c>Dispose</c> that no device <c>using</c> calls), are never written.
/// The call is reported for every dialect, as a call of a suspending device function in a lambda is
/// (BarrierUsageAnalyzer). <c>Gpu.SyncThreads()</c> outside a GPU function is CURI0042, which the analyzer reports.
/// </remarks>
internal static class StructMemberSuspendingCall
{
    /// <summary>
    /// Reports CURI0062 at <paramref name="invocation"/> when a struct member body is being written
    /// (<see cref="Emitter.CurrentStructType"/>) and <paramref name="method"/> reaches a barrier or warp shuffle, or is
    /// a warp intrinsic or grid barrier that splits the state machine.
    /// </summary>
    public static void FailIfInStructMember(InvocationExpressionSyntax invocation, IMethodSymbol method,
        ref TranspileContext context)
    {
        if (context.Emitter.CurrentStructType == null ||
            GetCallee(method, context.Query.SemanticModel.Compilation) is not { } callee)
        {
            return;
        }

        context.Reporter.Fail(CuriusDiagnostics.SuspendingCallInUnsupportedContext, invocation, method.Name,
            DescribeMember(invocation, context.Query.SemanticModel), callee);
    }

    /// <summary>
    /// Writes <c>Gpu.SyncThreads()</c> in the body of a struct member as the wait of the native stack model; returns
    /// <see langword="false"/> for another call, outside a struct member and on CUDA.
    /// </summary>
    /// <remarks>
    /// [WHY] A module holds one definition of a struct, whichever model its kernels run on, so the member cannot be
    /// written per model. A kernel on the state machine that calls it is CURI0062, and a module without stacks has a
    /// definition of the wait that fails (NativeModuleAssembler).
    /// </remarks>
    public static bool TryWriteBlockBarrier(IMethodSymbol method, ref TranspileContext context)
    {
        if (context.Emitter.CurrentStructType == null || context.Emitter.Dialect.IsCuda ||
            SyncIntrinsicClassifier.Classify(method).Kind != SyncIntrinsicKind.BlockBarrier)
        {
            return false;
        }

        context.Emitter.Writer.Append(CuriusInternalNames.NativeStack.MemberBarrier + "()");
        return true;
    }

    // The callee text of the message, or null for a call that does not split the state machine. A device function
    // called in the reduced extension form is CURI0003 (InvocationExpressionTranspilerRule.FailIfSuspendingExtension).
    private static string? GetCallee(IMethodSymbol method, Compilation compilation)
    {
        var intrinsic = SyncIntrinsicClassifier.Classify(method);
        return intrinsic.Kind switch
        {
            SyncIntrinsicKind.WarpShuffle => SplitPointPlacement.GetWarpCallee(intrinsic.Shuffle),
            SyncIntrinsicKind.GridBarrier => SplitPointPlacement.GridBarrierCallee,
            _ when method.ReducedFrom == null && SuspensionAnalysis.IsSuspendingFunction(method, compilation) =>
                SplitPointPlacement.SuspendingDeviceFunctionCallee,
            _ => null
        };
    }

    // The member whose body holds the call; a lambda or local function belongs to the member that declares it
    internal static string DescribeMember(SyntaxNode invocation, SemanticModel model)
    {
        var member = invocation.SyntaxTree == model.SyntaxTree
            ? model.GetEnclosingSymbol(invocation.SpanStart).GetDeclaringMember()
            : null;
        return member switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor } =>
                StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInStructConstructor),
            IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet } =>
                StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInStructPropertyAccessor),
            IMethodSymbol { MethodKind: MethodKind.Conversion } =>
                StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInStructConversionOperator),
            IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } =>
                StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInStructUserDefinedOperator),
            // A member initializer runs as part of the constructor
            IFieldSymbol or IPropertySymbol =>
                StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInStructConstructor),
            _ => StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInStructMethod)
        };
    }
}
