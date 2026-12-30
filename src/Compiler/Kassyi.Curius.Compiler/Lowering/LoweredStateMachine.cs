using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>A kernel or device function body lowered into a switch-based state machine, with the contents of its frame.</summary>
/// <param name="LoweredBody">The state machine body.</param>
/// <param name="ContextFields">Locals hoisted into the frame because they live across a suspension.</param>
/// <param name="CallSites">
/// Calls to device functions that may suspend, in frame index order. Call <c>i</c> keeps the callee's frame in the field
/// <c>__curius_call_frame_{i}</c>.
/// </param>
/// <param name="CopiedParameters">
/// By-value parameters of a kernel or device function that the body assigns. They are copied into the frame on the first
/// entry, because the caller (the launcher, for a kernel) passes the original value again on every resume. Empty when
/// the body has no split point, since it then runs once.
/// </param>
/// <param name="RegionCount">
/// The highest region number assigned by pre-lowering expansions so that subsequent inline expansions can continue from
/// a disjoint counter.
/// </param>
/// <param name="WarpSiteCount">
/// The warp collectives of the body (shuffles, votes, reductions, matches, <c>Gpu.SyncWarp</c>), numbered from 0. The
/// frame counts how often the thread reached each one, so that the lanes of a warp meet at the same instance of a call
/// that a loop repeats.
/// </param>
public sealed record LoweredStateMachine(
    BlockSyntax LoweredBody,
    IReadOnlyList<VariableDeclaratorSyntax> ContextFields,
    IReadOnlyList<InvocationExpressionSyntax> CallSites,
    IReadOnlyList<string> CopiedParameters,
    int RegionCount = 0,
    int WarpSiteCount = 0)
{
    /// <summary>
    /// The by-value ref struct parameters whose values the frame keeps, changed or not
    /// (<see cref="Analysis.KeptParameters"/>).
    /// Empty when the body has no split point.
    /// </summary>
    public ImmutableArray<KeptParameter> KeptParameters { get; init; } = ImmutableArray<KeptParameter>.Empty;

    /// <summary>
    /// The <c>ref</c> locals among <see cref="ContextFields"/>. Neither frame can hold one (a managed class has no ref
    /// fields, CS9059; the native frame would hold a copy of the target), so the managed state machine of such a body
    /// only throws, and each one is an error: CURI0039 from the analyzer when
    /// <see cref="HeldRefLocal.IsReportedLive"/>, otherwise CURI0003 from the generator (#1640).
    /// </summary>
    public ImmutableArray<HeldRefLocal> HeldRefLocals { get; init; } = ImmutableArray<HeldRefLocal>.Empty;

    /// <summary>
    /// The span locals among <see cref="ContextFields"/> that the CPU state machine declares again on every resume and
    /// that a state reads before it writes (<see cref="SpanAcrossStates"/>), without the ones that the analyzer
    /// reports. Each one is CURI0039 from the generator.
    /// </summary>
    public ImmutableArray<VariableDeclaratorSyntax> SpansAcrossStates { get; init; } =
        ImmutableArray<VariableDeclaratorSyntax>.Empty;

    /// <summary>
    /// The split points of the body that <see cref="StateMachineLowerer"/> made no state boundary for, because no pass
    /// brought them to the top level of the body. The thread would run such a call without a stop. Empty for a body
    /// that the state machine keeps.
    /// </summary>
    public ImmutableArray<InvocationExpressionSyntax> UnsplitPoints { get; init; } =
        ImmutableArray<InvocationExpressionSyntax>.Empty;

    /// <summary>
    /// The split points that the state machine keeps only when <see cref="KeepsOrder"/> holds for every method that the
    /// kernel reaches (<see cref="UsingSplitOrder.FindAroundUsing"/>).
    /// </summary>
    public ImmutableArray<InvocationExpressionSyntax> SplitsAroundUsing { get; init; } =
        ImmutableArray<InvocationExpressionSyntax>.Empty;

    /// <summary>
    /// Whether every split of the body is known to run in the C# order (<see cref="UsingSplitOrder.IsKept"/>); also
    /// <see langword="true"/> for a body lowered without the split pass of the IR, which does not ask.
    /// </summary>
    public bool KeepsOrder { get; init; } = true;

    /// <summary>
    /// Whether a <c>checked { }</c> or <c>unchecked { }</c> block of the source is gone from the body, because it held a
    /// split point: a text that takes the context from the body has to write it again.
    /// </summary>
    public bool FlattensOverflowContext { get; init; }

    /// <summary>
    /// The temporaries among <see cref="ContextFields"/> that hold a copy of a ref struct parameter for a by-value argument
    /// of a call that may suspend, and that the managed state machine takes from the parameter again on every resume
    /// (<see cref="SpanAcrossStates"/>).
    /// </summary>
    public ImmutableArray<VariableDeclaratorSyntax> ParameterCopies { get; init; } =
        ImmutableArray<VariableDeclaratorSyntax>.Empty;

    /// <summary>
    /// The parameters that a state changes and that a state after a split reads, although the resume passes the argument
    /// again (<see cref="ParameterAcrossStates"/>), without the ones that the analyzer reports. Each one is CURI0039 from
    /// the generator.
    /// </summary>
    public ImmutableArray<ParameterSyntax> ParametersAcrossStates { get; init; } =
        ImmutableArray<ParameterSyntax>.Empty;

    /// <summary>
    /// The gotos to an inner label of chained labels from another state (<see cref="StatePlan"/>), which
    /// <see cref="StateMachineLowerer"/> leaves as gotos into another case block. The generator reports
    /// each one that does not cross a barrier, as CURI0121 (<see cref="ChainedLabelJumpChecks.FindReported"/>; CURI0040 is
    /// the analyzer's); the managed body of such a method only throws where it runs (no goto).
    /// </summary>
    public ImmutableArray<ChainedLabelGoto> GotosToChainedLabelsAcrossStates { get; init; } =
        ImmutableArray<ChainedLabelGoto>.Empty;
}
