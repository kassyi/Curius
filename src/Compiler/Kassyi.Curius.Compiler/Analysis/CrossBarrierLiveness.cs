namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the locals that are live right after a point where the CPU dialects split the state machine of a kernel or
/// device function, on the spliced flow graph of its body (CURI0039, CURI0041, CURI0072;
/// #668 (A ref struct local that crosses a Gpu.SyncGrid gap is not diagnosed)).
/// </summary>
/// <remarks>
/// <para>
/// The graph and the split points are <see cref="SplicedFlowBuilder"/>'s; the reads, writes, splits and pins of each
/// node are <see cref="LivenessRecorder"/>'s. A local is live after a split when some path from the split reads it
/// before writing it. Declaring it, assigning it (rebinding a <c>ref</c> local), passing it as an <c>out</c> argument or
/// naming it as an element of a deconstruction writes it; any other use reads it, also a write through a <c>ref</c>
/// local, a span or a pointer. An assignment whose target is not the local itself (<c>span[i] = v</c>, <c>*p = v</c>,
/// compound, deconstruction, increment) evaluates its value first and its target last, as the lowering splits it (a
/// split in the value comes before the use of the target).
/// </para>
/// <para>
/// The liveness is the classic backward fixed point over the nodes of the graph, one bit per local
/// (<see cref="SplitLiveness"/>). A carrier (a delegate local) that is live after a split makes the locals its delegates
/// capture live there too; a pinned local is live after every split reachable from its pin (a forward fixed point).
/// </para>
/// <para>
/// The blocks of a <c>finally</c> region have no successor edges in the Roslyn graph. That is harmless today: a barrier
/// in the scope of a <c>using</c> is CURI0003 and <c>try</c> is CURI0038, so no split point lies in such a region.
/// </para>
/// <para>
/// CURI0072 (an iterator local) follows the same liveness: compared with the text order it reports a local used again
/// on the back edge of a loop, and no longer reports one whose later use is on a branch that the barrier does not reach.
/// </para>
/// <para>
/// A tracked by-value parameter is passed again when the state machine resumes, so it holds its argument after a split
/// unless it was changed before; <see cref="KeptParameters"/> says which changed ones the frame keeps. It counts only
/// after a split that a change reaches on some path (a forward fixed point) and where it is live. Assigning it, passing
/// it as an <c>out</c> or <c>ref</c> argument, naming it as an element of a deconstruction, taking a reference to it or
/// its address, writing one of its fields, calling a method or property accessor that may change it (not
/// <c>readonly</c>) or rebinding one of its <c>ref</c> fields changes it; a write through a <c>ref</c> field does not
/// (<see cref="ParameterChanges"/>, CURI0039, #965). Writing an element of an inline array or of a fixed-size buffer
/// inside it changes it as well, also through a local or a callee that takes a reference to the element
/// (<see cref="ParameterPartChanges"/>, #3065). Of a by-reference parameter the binding is tracked: a resume passes the
/// reference of the caller again, so a ref assignment (<c>x = ref y</c>) changes it.
/// </para>
/// </remarks>
internal static class CrossBarrierLiveness
{
    /// <summary>
    /// For each local of <paramref name="tracked"/>, whether it is live right after a split point of
    /// <paramref name="graph"/>, whose events <paramref name="recorder"/> recorded; for each by-value parameter of the
    /// method, whether it is live right after a split point that a change of it reaches.
    /// </summary>
    public static bool[] FindLiveAcrossSplit(SplicedFlowGraph graph, LivenessRecorder recorder,
        IReadOnlyList<ISymbol> tracked)
    {
        var solver = new SplitLiveness(recorder.LocalCount, recorder.Events, graph.GetSuccessors());
        var crossing = solver.FindLiveAcrossSplit();
        AddCarriedCaptures(recorder, crossing);
        if (recorder.HasPins)
        {
            solver.AddPinnedAcrossSplit(crossing);
        }

        var changedCrossing = recorder.HasChanges ? solver.FindChangedLiveAcrossSplit() : null;
        var result = new bool[tracked.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = recorder.IndexOf(tracked[i]) is var index and >= 0 &&
                        (tracked[i] is IParameterSymbol
                            ? changedCrossing != null && SplitLiveness.IsSet(changedCrossing, index)
                            : SplitLiveness.IsSet(crossing, index));
        }

        return result;
    }

    // A carrier live after a split keeps the captures of its delegates live there
    private static void AddCarriedCaptures(LivenessRecorder recorder, ulong[] crossing)
    {
        foreach (var pair in recorder.CarrierCaptures)
        {
            if (!SplitLiveness.IsSet(crossing, pair.Key))
            {
                continue;
            }

            foreach (var captured in pair.Value)
            {
                crossing[captured / 64] |= 1UL << (captured % 64);
            }
        }
    }
}
