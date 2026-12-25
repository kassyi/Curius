namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Solves which keys (locals or parameters, by index) are live right after a split of a state machine, on any flow
/// graph whose nodes hold <see cref="LivenessEvent"/>s. A set of keys is a bit set, one <see langword="ulong"/> per 64
/// keys.
/// </summary>
/// <remarks>
/// <see cref="CrossBarrierLiveness"/> gives it the flow graph of the source (the analyzer), and
/// <see cref="Lowering.ParameterAcrossStates"/> the one of the lowered state machine, where a resume is an edge from
/// the split to the next state.
/// </remarks>
/// <param name="keyCount">The number of keys.</param>
/// <param name="events">The events of each node, in the order they run.</param>
/// <param name="successors">The nodes that may follow each node.</param>
internal sealed class SplitLiveness(
    int keyCount,
    IReadOnlyList<ImmutableArray<LivenessEvent>.Builder> events,
    ImmutableArray<int>[] successors)
{
    private readonly int _words = (keyCount + 63) / 64;

    // The keys live where each node starts, solved on first use
    private ulong[][]? _liveIn;

    /// <summary>Whether <paramref name="bits"/> holds the key <paramref name="index"/>.</summary>
    public static bool IsSet(ulong[] bits, int index) => (bits[index / 64] & (1UL << (index % 64))) != 0;

    /// <summary>The keys that some path from a split reads before writing them.</summary>
    public ulong[] FindLiveAcrossSplit()
    {
        var liveIn = _liveIn ??= SolveLiveIn();
        var live = new ulong[_words];
        var crossing = new ulong[_words];
        for (var node = 0; node < events.Count; node++)
        {
            LiveOut(node, liveIn, live);
            ApplyBackward(events[node], live, crossing);
        }

        return crossing;
    }

    /// <summary>
    /// The keys that are live right after a split that a change of them reaches: the live set after each split, then
    /// the forward fixed point of the changed keys.
    /// </summary>
    /// <remarks>
    /// [WHY] A resume undoes a change, but the forward pass may keep it: when the key is live after a later split and
    /// nothing wrote it in between, it is live after the earlier split too, and a write in between is a change itself.
    /// </remarks>
    public ulong[] FindChangedLiveAcrossSplit()
    {
        var liveAfterSplit = FindLiveAfterEachSplit();
        var crossing = new ulong[_words];
        var changedIn = CreateSets();
        var changed = new ulong[_words];
        bool grew;
        do
        {
            grew = false;
            for (var node = 0; node < events.Count; node++)
            {
                changedIn[node].AsSpan().CopyTo(changed);
                for (var i = 0; i < events[node].Count; i++)
                {
                    var flowEvent = events[node][i];
                    if (flowEvent.Kind == LivenessEventKind.Change)
                    {
                        changed[flowEvent.Local / 64] |= 1UL << (flowEvent.Local % 64);
                    }
                    else if (flowEvent.Kind == LivenessEventKind.Split)
                    {
                        var liveAfter = liveAfterSplit[node][i];
                        for (var word = 0; word < _words; word++)
                        {
                            crossing[word] |= changed[word] & liveAfter[word];
                        }
                    }
                }

                foreach (var successor in successors[node])
                {
                    grew |= Or(changedIn[successor], changed);
                }
            }
        } while (grew);

        return crossing;
    }

    /// <summary>
    /// Adds the keys that some path to a split pins (the forward fixed point of the pinned keys) to
    /// <paramref name="crossing"/>.
    /// </summary>
    public void AddPinnedAcrossSplit(ulong[] crossing)
    {
        var pinnedIn = CreateSets();
        var pinned = new ulong[_words];
        bool changed;
        do
        {
            changed = false;
            for (var node = 0; node < events.Count; node++)
            {
                pinnedIn[node].AsSpan().CopyTo(pinned);
                ApplyForward(events[node], pinned, crossing);
                foreach (var successor in successors[node])
                {
                    changed |= Or(pinnedIn[successor], pinned);
                }
            }
        } while (changed);
    }

    // The live-in set of each node: the backward fixed point
    private ulong[][] SolveLiveIn()
    {
        var liveIn = CreateSets();
        var live = new ulong[_words];
        bool changed;
        do
        {
            changed = false;
            for (var node = events.Count - 1; node >= 0; node--)
            {
                LiveOut(node, liveIn, live);
                ApplyBackward(events[node], live, crossing: null);
                if (!live.AsSpan().SequenceEqual(liveIn[node]))
                {
                    live.AsSpan().CopyTo(liveIn[node]);
                    changed = true;
                }
            }
        } while (changed);

        return liveIn;
    }

    // The live set right after each split, by node and event (backward from the solved live-in sets)
    private ulong[][][] FindLiveAfterEachSplit()
    {
        var liveIn = _liveIn ??= SolveLiveIn();
        var liveAfterSplit = new ulong[events.Count][][];
        var live = new ulong[_words];
        for (var node = 0; node < events.Count; node++)
        {
            var atEvent = liveAfterSplit[node] = new ulong[events[node].Count][];
            LiveOut(node, liveIn, live);
            for (var i = events[node].Count - 1; i >= 0; i--)
            {
                if (events[node][i].Kind == LivenessEventKind.Split)
                {
                    atEvent[i] = (ulong[])live.Clone();
                }

                ApplyEvent(events[node][i], live);
            }
        }

        return liveAfterSplit;
    }

    private ulong[][] CreateSets()
    {
        var sets = new ulong[events.Count][];
        for (var i = 0; i < sets.Length; i++)
        {
            sets[i] = new ulong[_words];
        }

        return sets;
    }

    // The union of the live-in sets of the successors of node, into live
    private void LiveOut(int node, ulong[][] liveIn, ulong[] live)
    {
        Array.Clear(live, 0, live.Length);
        foreach (var successor in successors[node])
        {
            Or(live, liveIn[successor]);
        }
    }

    // Runs events forward from the keys pinned at the start of their node; adds to crossing those pinned at a split
    private static void ApplyForward(ImmutableArray<LivenessEvent>.Builder nodeEvents, ulong[] pinned, ulong[] crossing)
    {
        foreach (var flowEvent in nodeEvents)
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

    // Runs events backward from the keys live at the end of their node; adds to crossing the keys live after a split
    private static void ApplyBackward(ImmutableArray<LivenessEvent>.Builder nodeEvents, ulong[] live, ulong[]? crossing)
    {
        for (var i = nodeEvents.Count - 1; i >= 0; i--)
        {
            var flowEvent = nodeEvents[i];
            if (flowEvent.Kind == LivenessEventKind.Split && crossing != null)
            {
                Or(crossing, live);
            }

            ApplyEvent(flowEvent, live);
        }
    }

    // A read makes the key live before the event, a write ends its liveness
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
}
