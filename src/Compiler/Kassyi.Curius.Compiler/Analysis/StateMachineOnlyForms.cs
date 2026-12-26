#pragma warning disable SA1402 // The enums and the row type are the vocabulary of the table beside them

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The forms that a diagnostic reports today because of the CPU state machine: the closed set that
/// <see cref="StateMachineOnlyForms.Describe"/> answers for. One member per diagnostic, per CURI0003 text and per
/// context of CURI0062.
/// </summary>
/// <remarks>
/// A diagnostic belongs here when its message or its CURI0003 text names the state machine or a barrier the state
/// machine splits at, or when only the state machine lowering reports it. The rules of iterators (CURI0072) are not
/// here: they belong to the iterator lowering, which every target uses. Neither is CURI0042 (a barrier called outside
/// GPU code), whose message names the state machine but which no CPU model can run.
/// </remarks>
internal enum StateMachineOnlyForm
{
    /// <summary>A ref or ref struct variable live across a split (CURI0039).</summary>
    HeldRefStruct,

    /// <summary>
    /// A ref local the state machine would keep in its frame: rebound with <c>= ref</c>, used in another switch
    /// section, or a ref foreach variable (CURI0003).
    /// </summary>
    HeldRefLocal,

    /// <summary>A pointer to a local or <c>stackalloc</c> block live across a split (CURI0041).</summary>
    HeldStackPointer,

    /// <summary>A captured variable that outlives its scope in a frame the state machine cannot copy (CURI0127).</summary>
    CapturedVariableOutlivesScope,

    /// <summary>A device function of another assembly that has only a stack form (CURI0089).</summary>
    StackOnlyImport,

    /// <summary>A recursive local function that contains a barrier (CURI0045).</summary>
    RecursiveLocalFunctionWithBarrier,

    /// <summary>A device function that reaches a barrier and calls itself (CURI0061).</summary>
    RecursiveSuspendingDeviceFunction,

    /// <summary>An instance device function that reaches a barrier or warp collective (CURI0066).</summary>
    SuspendingInstanceDeviceFunction,

    /// <summary>A barrier in a <c>fixed</c> block (CURI0043).</summary>
    BarrierInFixedStatement,

    /// <summary>A barrier in the scope of a <c>using</c> statement or declaration (CURI0003).</summary>
    BarrierInUsingScope,

    /// <summary>A <c>goto</c> that jumps across a barrier (CURI0040).</summary>
    GotoAcrossBarrier,

    /// <summary>A <c>goto</c> to an inner label of chained labels, from another state (CURI0121).</summary>
    GotoToChainedLabelAcrossStates,

    SuspendingCallInLambda,
    SuspendingCallInLocalFunction,
    SuspendingCallInSwitchExpressionArm,
    SuspendingCallInWhenClause,
    SuspendingCallAfterNullConditional,
    SuspendingCallInCoalesceRightOperand,
    SuspendingCallInUsingStatement,
    SuspendingCallInFixedStatement,
    SuspendingCallInUsingDeclarationScope,
    SuspendingCallWithByReferenceArgument,
    SuspendingCallWithRefStructValue,
    SuspendingCallInReselectedReceiverArgument,
    SuspendingCallInCollectionInitializer,
    SuspendingCallInRefReturnTargetValue,
    SuspendingCallAfterRefStructValue,
    SuspendingCallAfterReferenceArgument,
    SuspendingCallInInitializerAfterOperand,
    SuspendingCallInStructConstructor,
    SuspendingCallInStructPropertyAccessor,
    SuspendingCallInStructConversionOperator,
    SuspendingCallInStructUserDefinedOperator,
    SuspendingCallInStructMethod,
    SuspendingCallThroughDelegate,
    SuspendingCallThroughOperatorMacro
}

/// <summary>Where a form runs: a column of the form table.</summary>
internal enum FormColumn
{
    NativeStack,
    ManagedStack,
    Cuda
}

/// <summary>What one column does with a form.</summary>
internal enum FormSupport
{
    /// <summary>Nothing shows what the column does with the form. Treated as not supported.</summary>
    Unknown,

    /// <summary>A test runs the form on the column with the values C# defines.</summary>
    Runs,

    /// <summary>The column cannot run the form, by its definition.</summary>
    Rejected
}

/// <summary>One row of the form table.</summary>
/// <param name="DiagnosticId">The diagnostic that reports the form today.</param>
/// <param name="Context">The context text of CURI0062; <see langword="null"/> for the other diagnostics.</param>
/// <param name="LiftedOnStacks">
/// Whether the diagnostic is dropped today when the CPU paths run the method on stacks. Most rows ask
/// <see cref="CpuModelChoice.RunsOnStacksOnEveryPath"/> for the method. <see cref="StateMachineOnlyForm.StackOnlyImport"/>
/// (CURI0089) asks the same, and the project switches where no CPU path is built or the member has no model of its own.
/// </param>
/// <param name="NativeStack">What the native stack form does with it.</param>
/// <param name="ManagedStack">What the managed stack form does with it.</param>
/// <param name="Cuda">What CUDA does with it.</param>
internal readonly record struct StateMachineOnlyFormInfo(
    string DiagnosticId,
    string? Context,
    bool LiftedOnStacks,
    FormSupport NativeStack,
    FormSupport ManagedStack,
    FormSupport Cuda)
{
    /// <summary>What <paramref name="column"/> does with the form.</summary>
    public FormSupport Support(FormColumn column) => column switch
    {
        FormColumn.NativeStack => NativeStack,
        FormColumn.ManagedStack => ManagedStack,
        FormColumn.Cuda => Cuda,
        _ => throw new ArgumentOutOfRangeException(nameof(column), column, null)
    };
}

/// <summary>
/// The table of forms that only the state machine cannot keep: for each, the diagnostic that reports it and what the
/// native stack form, the managed stack form and CUDA do with it. Data only: nothing reads the cells yet except its
/// tests; the choice of a model per kernel will.
/// </summary>
/// <remarks>
/// <para>
/// The lookup is a <c>switch</c> over the enum without a discard arm, so a new member that is not added here does not
/// compile (a member that is cast from a number throws). The context texts of CURI0062 are written only here, and
/// every site that reports one reads them from here.
/// </para>
/// <para>
/// A cell is <see cref="FormSupport.Runs"/> only where a test runs the form with the values of C# on that column (the
/// test is named in the comment of the row, and checked by the table test). A cell is
/// <see cref="FormSupport.Unknown"/> where no test shows it: a diagnostic that is reported on a column today does not
/// show that the column cannot run the form. The CUDA cells of the stack tests stay Unknown: those tests are compiled
/// only when both CPU paths are on stacks (<c>CURIUS_BOTH_STACKS</c>), and no recipe or CI job builds the CUDA tests
/// that way.
/// </para>
/// </remarks>
internal static class StateMachineOnlyForms
{
    private static string RefStructId => CuriusDiagnostics.CrossBarrierRefStructProhibited.Id;

    private static string LocalPointerId => CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id;

    private static string RecursiveBarrierId => CuriusDiagnostics.RecursiveBarrierProhibited.Id;

    private static string SuspendingCallId => CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id;

    private static string DeviceExportUnusableId => CuriusDiagnostics.DeviceExportUnusable.Id;

    private static string CapturedVariableId => CuriusDiagnostics.CapturedVariableOutlivesScope.Id;

    private static string UnsupportedSyntaxId => CuriusDiagnostics.UnsupportedSyntax.Id;

    private static string RecursiveDeviceFunctionId => CuriusDiagnostics.RecursiveDeviceFunctionBarrierProhibited.Id;

    private static string InstanceDeviceFunctionId => CuriusDiagnostics.InstanceDeviceFunctionNotSupported.Id;

    private static string FixedBlockBarrierId => CuriusDiagnostics.FixedBlockBarrierProhibited.Id;

    private static string CrossBarrierGotoId => CuriusDiagnostics.CrossBarrierGotoProhibited.Id;

    private static string ChainedLabelGotoId => CuriusDiagnostics.GotoToChainedLabelAcrossStates.Id;

    /// <summary>The row of <paramref name="form"/>.</summary>
    public static StateMachineOnlyFormInfo Describe(StateMachineOnlyForm form) => form switch
    {
        // Tests: StackLiftedLocalsDifferentialTests.LocalKeptAcrossBarrier_EveryPath_GivesTheValuesOfTheCSharp
        // (SpanAcrossBarrier, RefLocalAcrossBarrier, RefForEachAcrossBarrier)
        StateMachineOnlyForm.HeldRefStruct => new(RefStructId, null, true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Dropped by HeldRefLocalReports when the method runs on stacks on every path
        // (StackModelLiftDiagnosticsTests). Tests: AutoCpuModelTests.ReboundRefLocalKernel_EveryPath_GivesTheValuesOfTheCSharp;
        // no test runs one used in another switch section on stacks
        StateMachineOnlyForm.HeldRefLocal => new(UnsupportedSyntaxId, null, true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Tests: the same test (LocalAddressAcrossBarrier, StackallocAcrossBarrier)
        StateMachineOnlyForm.HeldStackPointer => new(LocalPointerId, null, true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Tests: LambdaCaptureTests.ForeachVariableCapture_BarrierInLoop_ReadsItsOwnIteration (native and managed);
        // no test runs it on CUDA
        StateMachineOnlyForm.CapturedVariableOutlivesScope => new(CapturedVariableId, null, true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Tests: AutoCpuModelTests.StackOnlyImportKernel_EveryPath_GivesTheValuesOfTheCSharp; no test runs it on CUDA
        StateMachineOnlyForm.StackOnlyImport => new(DeviceExportUnusableId, null, true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Reported on every dialect and model, also on stacks and on CUDA; no test runs it
        StateMachineOnlyForm.RecursiveLocalFunctionWithBarrier => new(RecursiveBarrierId, null, false,
            FormSupport.Unknown, FormSupport.Unknown, FormSupport.Unknown),

        // Reported on every model, also on stacks: CURI0061, CURI0043, CURI0003 and CURI0040 by the analyzer, CURI0121
        // by the generator, CURI0066 by both; CURI0121 and CURI0066 also on CUDA. No test runs them
        StateMachineOnlyForm.RecursiveSuspendingDeviceFunction => Unrun(RecursiveDeviceFunctionId),
        StateMachineOnlyForm.SuspendingInstanceDeviceFunction => Unrun(InstanceDeviceFunctionId),
        StateMachineOnlyForm.BarrierInFixedStatement => Unrun(FixedBlockBarrierId),
        StateMachineOnlyForm.BarrierInUsingScope => Unrun(UnsupportedSyntaxId),
        StateMachineOnlyForm.GotoAcrossBarrier => Unrun(CrossBarrierGotoId),
        StateMachineOnlyForm.GotoToChainedLabelAcrossStates => Unrun(ChainedLabelGotoId),

        // CURI0062 where the placement of a split is the problem. Reported on every model, also on stacks; no test runs
        // them
        StateMachineOnlyForm.SuspendingCallInLambda => Suspending(
            "in a lambda or anonymous method"),
        StateMachineOnlyForm.SuspendingCallInLocalFunction => Suspending(
            "in a local function"),
        StateMachineOnlyForm.SuspendingCallInSwitchExpressionArm => Suspending(
            "in a switch expression arm"),
        StateMachineOnlyForm.SuspendingCallInWhenClause => Suspending(
            "in a 'when' clause"),
        StateMachineOnlyForm.SuspendingCallAfterNullConditional => Suspending(
            "after '?.'"),
        StateMachineOnlyForm.SuspendingCallInCoalesceRightOperand => Suspending(
            "as the right operand of '??'"),
        StateMachineOnlyForm.SuspendingCallInUsingStatement => Suspending(
            "in a using statement"),
        StateMachineOnlyForm.SuspendingCallInFixedStatement => Suspending(
            "in a fixed statement"),
        StateMachineOnlyForm.SuspendingCallInUsingDeclarationScope => Suspending(
            "in the scope of a using declaration"),

        // Dropped when every CPU path runs the kernel on stacks (BarrierUsageAnalyzer.IsStackOnly), where the call is not
        // resumed. Tests: SplitOperandOrderStackDifferentialTests.Kernel_ReferenceOrSpanBeforeASplit_IsEvaluatedBeforeTheOperandsAfterIt
        // (RefCallFieldArgument, RefReadOnlyCallArgument, RefCallInArgument)
        StateMachineOnlyForm.SuspendingCallWithByReferenceArgument => new(SuspendingCallId,
            "with a by-reference argument that a call, a property or a ref conditional selects", true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Dropped like the row above. Test: AutoCpuModelTests (RefStructValueArgumentKernel)
        StateMachineOnlyForm.SuspendingCallWithRefStructValue => new(SuspendingCallId,
            "with a ref struct value, not a variable, as an argument", true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Reported on every model, also on stacks. The analyzer is off in the test that runs the form on them, so the
        // cells say what runs, not that the diagnostic is lifted. Same test (RefCallReceiver)
        StateMachineOnlyForm.SuspendingCallInReselectedReceiverArgument => new(SuspendingCallId,
            "in an argument of a struct call whose receiver is selected by a call, a property or a ref conditional",
            false,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // A stopgap until the CPU paths run on stacks (CollectionInitializerSplitContext); no test runs it
        StateMachineOnlyForm.SuspendingCallInCollectionInitializer => Suspending(
            "in the initializer of a creation with a collection initializer, where C# evaluates another value, an Add " +
            "call or a constructor before it"),

        // Dropped when every CPU path runs the kernel on stacks (BarrierUsageAnalyzer.IsStackOnly). Tests: the
        // SplitOperandOrderStackDifferentialTests test above (RefCallTarget, RefCallFieldTarget, RefCallCompoundTarget)
        StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue => new(SuspendingCallId,
            "in a value assigned to a variable that a call or a property selects by reference", true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Dropped like the row above. Tests: the same test (SpanReceiverOfASplitArgument, SpanIndexWritesReceiver)
        StateMachineOnlyForm.SuspendingCallAfterRefStructValue => new(SuspendingCallId,
            "after an earlier operand of the same expression evaluated a ref struct value", true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Dropped like the row above. Tests: the same test (RefCallArgumentBeforeASplit)
        StateMachineOnlyForm.SuspendingCallAfterReferenceArgument => new(SuspendingCallId,
            "after an earlier argument that a call, a property or a ref conditional selects by reference", true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // Only a value that a temporary cannot hold, or whose members cannot be assigned later (ConstructorOrder): the
        // lowering keeps the order of the others on every model. Dropped when every CPU path runs the kernel on stacks
        // and the kernel does not reach Warp.ActiveMask(), whose structured passes split the statement as the state
        // machine does. Tests: the same test
        // (ConstructorBeforeASplit, WithOperandBeforeASplit)
        StateMachineOnlyForm.SuspendingCallInInitializerAfterOperand => new(SuspendingCallId,
            "in an initializer, where C# runs the constructor or the operand of 'with' before it", true,
            FormSupport.Runs, FormSupport.Runs, FormSupport.Unknown),

        // StructMemberSuspendingCall reports these on every model, because the state machine does not lower a struct
        // member body; a stack form could suspend in it as in any call, so a limit of today, not of the form. Only
        // the accessor is reported under the stacks in a test
        // (SuspendingOperatorMacroDiagnosticsTests.SuspendingOperatorMacro_AcrossDialectsAndModels_ReportsCuri0062AtOperatorSpan)
        StateMachineOnlyForm.SuspendingCallInStructConstructor => StructMember(
            "in a constructor"),
        StateMachineOnlyForm.SuspendingCallInStructPropertyAccessor => StructMember(
            "in a property accessor"),
        StateMachineOnlyForm.SuspendingCallInStructConversionOperator => StructMember(
            "in a conversion operator"),
        StateMachineOnlyForm.SuspendingCallInStructUserDefinedOperator => StructMember(
            "in a user-defined operator"),
        StateMachineOnlyForm.SuspendingCallInStructMethod => StructMember(
            "in a method of a struct"),

        StateMachineOnlyForm.SuspendingCallThroughDelegate => Suspending(
            "through a delegate"),

        // Reported on every dialect and model (GpuOperatorMacroTranspiler.FailIfSuspendingTarget) until the stack forms
        // give an operator macro a barrier frame; a limit of today, not of the form, so not Rejected.
        // SuspendingOperatorMacroDiagnosticsTests.SuspendingOperatorMacro_AcrossDialectsAndModels_ReportsCuri0062AtOperatorSpan
        // shows it reported under both stacks
        StateMachineOnlyForm.SuspendingCallThroughOperatorMacro => Suspending(
            "through an operator macro")
    };

    /// <summary>The context text of CURI0062 for <paramref name="form"/>.</summary>
    /// <exception cref="InvalidOperationException">The form is not reported with CURI0062.</exception>
    public static string ContextOf(StateMachineOnlyForm form) =>
        Describe(form).Context ??
        throw new InvalidOperationException($"{form} is reported with {Describe(form).DiagnosticId}, which has no context.");

    // A CURI0062 context that no test runs on any column; reported on every model
    private static StateMachineOnlyFormInfo Suspending(string context) => new(SuspendingCallId, context, false,
        FormSupport.Unknown, FormSupport.Unknown, FormSupport.Unknown);

    // A CURI0062 context in a struct member body: reported on every model, no test runs it
    private static StateMachineOnlyFormInfo StructMember(string context) => Suspending(context);

    // A form of another diagnostic that is reported on every model and that no test runs
    private static StateMachineOnlyFormInfo Unrun(string diagnosticId) => new(diagnosticId, null, false,
        FormSupport.Unknown, FormSupport.Unknown, FormSupport.Unknown);
}
