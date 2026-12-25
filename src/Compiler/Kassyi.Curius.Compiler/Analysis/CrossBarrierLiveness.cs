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
/// The liveness is the classic backward fixed point over the nodes of the graph, one bit per local. A carrier (a
/// delegate local) that is live after a split makes the locals its delegates capture live there too; a pinned local is
/// live after every split reachable from its pin (a forward fixed point).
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
/// unless it was changed before. It counts only after a split that a change reaches on some path (a forward fixed point)
/// and where it is live. Assigning it, passing it as an <c>out</c> or <c>ref</c> argument, naming it as an element of a
/// deconstruction, taking a reference to it or its address, writing one of its fields, calling a method or property
/// accessor that may change it (not <c>readonly</c>) or rebinding one of its <c>ref</c> fields changes it; a write through
/// a <c>ref</c> field does not (<see cref="ParameterChanges"/>, CURI0039, #965).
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
        var liveIn = SolveLiveIn(graph, recorder);
        var crossing = FindCrossing(graph, recorder, liveIn);
        AddCarriedCaptures(recorder, crossing, crossing);
        if (recorder.HasPins)
        {
            AddPinnedAcrossSplit(graph, recorder, crossing);
        }

        var changedCrossing = recorder.HasChanges
            ? FindReachedLiveAcrossSplit(graph, recorder, liveIn, ApplyChange, out _)
            : null;
        var result = new bool[tracked.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = recorder.IndexOf(tracked[i]) is var index and >= 0 &&
                        (tracked[i] is IParameterSymbol
                            ? changedCrossing != null && IsSet(changedCrossing, index)
                            : IsSet(crossing, index));
        }

        return result;
    }

    /// <summary>
    /// For each local of <paramref name="tracked"/>, whether it is live right after a split point that a value of interest
    /// reaches in it (a forward fixed point over the writes).
    /// </summary>
    /// <param name="graph">The flow graph of the method.</param>
    /// <param name="recorder">The events of <paramref name="graph"/>.</param>
    /// <param name="tracked">The locals to answer for.</param>
    /// <param name="holds">
    /// Whether a written value is of interest; its second argument tells whether a local holds one where it is written.
    /// </param>
    /// <remarks>
    /// A write of any other value ends the interest. A local that is live only because a delegate captured it counts
    /// when it holds such a value anywhere.
    /// </remarks>
    public static bool[] FindValueLiveAcrossSplit(SplicedFlowGraph graph, LivenessRecorder recorder,
        IReadOnlyList<ISymbol> tracked, Func<ExpressionSyntax, Func<ISymbol, bool>, bool> holds)
    {
        var liveIn = SolveLiveIn(graph, recorder);
        var crossing = FindReachedLiveAcrossSplit(graph, recorder, liveIn, ApplyWrite, out var held);
        var captured = new ulong[crossing.Length];
        if (recorder.HasPins)
        {
            AddPinnedAcrossSplit(graph, recorder, captured);
        }

        var carried = FindCrossing(graph, recorder, liveIn);
        AddCarriedCaptures(recorder, carried, captured);
        var result = new bool[tracked.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = recorder.IndexOf(tracked[i]) is var index and >= 0 &&
                        (IsSet(crossing, index) || (IsSet(captured, index) && IsSet(held, index)));
        }

        return result;

        void ApplyWrite(LivenessEvent flowEvent, ulong[] holding)
        {
            if (flowEvent.Kind != LivenessEventKind.Write)
            {
                return;
            }

            var bit = 1UL << (flowEvent.Local % 64);
            if (flowEvent.Value is { } value &&
                holds(value, local => recorder.IndexOf(local) is var index and >= 0 && IsSet(holding, index)))
            {
                holding[flowEvent.Local / 64] |= bit;
            }
            else
            {
                holding[flowEvent.Local / 64] &= ~bit;
            }
        }
    }

    // The locals live after each split, from the live-in sets
    private static ulong[] FindCrossing(SplicedFlowGraph graph, LivenessRecorder recorder, ulong[][] liveIn)
    {
        var words = (recorder.LocalCount + 63) / 64;
        var live = new ulong[words];
        var crossing = new ulong[words];
        for (var i = 0; i < graph.Nodes.Length; i++)
        {
            LiveOut(graph.Nodes[i], liveIn, live);
            ApplyBackward(recorder.EventsOf(i), live, crossing);
        }

        return crossing;
    }

    // The live-in set of each node: the backward fixed point
    private static ulong[][] SolveLiveIn(SplicedFlowGraph graph, LivenessRecorder recorder)
    {
        var words = (recorder.LocalCount + 63) / 64;
        var count = graph.Nodes.Length;
        var liveIn = new ulong[count][];
        for (var i = 0; i < liveIn.Length; i++)
        {
            liveIn[i] = new ulong[words];
        }

        var live = new ulong[words];
        bool changed;
        do
        {
            changed = false;
            for (var i = count - 1; i >= 0; i--)
            {
                LiveOut(graph.Nodes[i], liveIn, live);
                ApplyBackward(recorder.EventsOf(i), live, crossing: null);
                if (!live.AsSpan().SequenceEqual(liveIn[i]))
                {
                    live.AsSpan().CopyTo(liveIn[i]);
                    changed = true;
                }
            }
        } while (changed);

        return liveIn;
    }

    private static void ApplyChange(LivenessEvent flowEvent, ulong[] changed)
    {
        if (flowEvent.Kind == LivenessEventKind.Change)
        {
            changed[flowEvent.Local / 64] |= 1UL << (flowEvent.Local % 64);
        }
    }

    // The variables live right after a split that a mark of them reaches: the live set after each split (backward from
    // the solved live-in sets), then the forward fixed point of the marks that apply sets and clears. Also the variables
    // marked anywhere
    private static ulong[] FindReachedLiveAcrossSplit(SplicedFlowGraph graph, LivenessRecorder recorder,
        ulong[][] liveIn, Action<LivenessEvent, ulong[]> apply, out ulong[] anywhere)
    {
        var words = (recorder.LocalCount + 63) / 64;
        var liveAfterSplit = new ulong[graph.Nodes.Length][][];
        var live = new ulong[words];
        foreach (var node in graph.Nodes)
        {
            var events = recorder.EventsOf(node.Index);
            var atEvent = liveAfterSplit[node.Index] = new ulong[events.Count][];
            LiveOut(node, liveIn, live);
            for (var i = events.Count - 1; i >= 0; i--)
            {
                if (events[i].Kind == LivenessEventKind.Split)
                {
                    atEvent[i] = (ulong[])live.Clone();
                }

                ApplyEvent(events[i], live);
            }
        }

        var crossing = new ulong[words];
        anywhere = new ulong[words];
        var changedIn = new ulong[graph.Nodes.Length][];
        for (var i = 0; i < changedIn.Length; i++)
        {
            changedIn[i] = new ulong[words];
        }

        var changed = new ulong[words];
        bool grew;
        do
        {
            grew = false;
            foreach (var node in graph.Nodes)
            {
                changedIn[node.Index].AsSpan().CopyTo(changed);
                var events = recorder.EventsOf(node.Index);
                for (var i = 0; i < events.Count; i++)
                {
                    var flowEvent = events[i];
                    apply(flowEvent, changed);
                    Or(anywhere, changed);
                    if (flowEvent.Kind == LivenessEventKind.Split)
                    {
                        var liveAfter = liveAfterSplit[node.Index][i];
                        for (var word = 0; word < words; word++)
                        {
                            crossing[word] |= changed[word] & liveAfter[word];
                        }
                    }
                }

                foreach (var successor in node.Successors)
                {
                    grew |= Or(changedIn[successor], changed);
                }
            }
        } while (grew);

        return crossing;
    }

    // A carrier live after a split (in crossing) keeps the captures of its delegates live there: added to captures
    private static void AddCarriedCaptures(LivenessRecorder recorder, ulong[] crossing, ulong[] captures)
    {
        foreach (var pair in recorder.CarrierCaptures)
        {
            if (!IsSet(crossing, pair.Key))
            {
                continue;
            }

            foreach (var captured in pair.Value)
            {
                captures[captured / 64] |= 1UL << (captured % 64);
            }
        }
    }

    // The forward fixed point of the pinned locals: a local pinned on some path to a split is added to crossing
    private static void AddPinnedAcrossSplit(SplicedFlowGraph graph, LivenessRecorder recorder, ulong[] crossing)
    {
        var pinnedIn = new ulong[graph.Nodes.Length][];
        for (var i = 0; i < pinnedIn.Length; i++)
        {
            pinnedIn[i] = new ulong[crossing.Length];
        }

        var pinned = new ulong[crossing.Length];
        bool changed;
        do
        {
            changed = false;
            foreach (var node in graph.Nodes)
            {
                pinnedIn[node.Index].AsSpan().CopyTo(pinned);
                ApplyForward(recorder.EventsOf(node.Index), pinned, crossing);
                foreach (var successor in node.Successors)
                {
                    changed |= Or(pinnedIn[successor], pinned);
                }
            }
        } while (changed);
    }

    // Runs events forward from the locals pinned at the start of their node; adds to crossing those pinned at a split
    private static void ApplyForward(ImmutableArray<LivenessEvent>.Builder events, ulong[] pinned, ulong[] crossing)
    {
        foreach (var flowEvent in events)
        {
            switch (flowEvent.Kind)
            {
                case LivenessEventKind.Pin:
                    pinned[flowEvent.Local / 64] |= 1UL << (flowEvent.Local % 64);
                    break;
                case LivenessEventKind.Split:
                    Or(crossing, pinned);
                    break;
            }
        }
    }

    // target |= bits; whether target changed
    private static bool Or(ulong[] target, ulong[] bits)
    {
        var changed = false;
        for (var word = 0; word < target.Length; word++)
        {
            var merged = target[word] | bits[word];
            changed |= merged != target[word];
            target[word] = merged;
        }

        return changed;
    }

    // The union of the live-in sets of the successors of node, into live
    private static void LiveOut(SplicedFlowNode node, ulong[][] liveIn, ulong[] live)
    {
        Array.Clear(live, 0, live.Length);
        foreach (var successor in node.Successors)
        {
            Or(live, liveIn[successor]);
        }
    }

    // Runs events backward from the locals live at the end of their node; adds to crossing the locals live after a split
    private static void ApplyBackward(ImmutableArray<LivenessEvent>.Builder events, ulong[] live, ulong[]? crossing)
    {
        for (var i = events.Count - 1; i >= 0; i--)
        {
            var flowEvent = events[i];
            if (flowEvent.Kind == LivenessEventKind.Split && crossing != null)
            {
                Or(crossing, live);
            }

            ApplyEvent(flowEvent, live);
        }
    }

    // A read makes the variable live before the event, a write ends its liveness
    private static void ApplyEvent(LivenessEvent flowEvent, ulong[] live)
    {
        switch (flowEvent.Kind)
        {
            case LivenessEventKind.Read:
                live[flowEvent.Local / 64] |= 1UL << (flowEvent.Local % 64);
                break;
            case LivenessEventKind.Write:
                live[flowEvent.Local / 64] &= ~(1UL << (flowEvent.Local % 64));
                break;
        }
    }

    private static bool IsSet(ulong[] bits, int index) => (bits[index / 64] & (1UL << (index % 64))) != 0;
}
