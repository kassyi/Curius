namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Runs the bodies of a <see cref="UniformityDelegateCall"/> on the state at the call: what they write outside
/// themselves, and what they return, is then as variant as the values they read there make it.
/// </summary>
/// <remarks>
/// The bodies may run in any order and any number of times, so one state collects what every node of them leaves, until
/// it stops growing. Writes to the memory that the threads share are not followed here.
/// </remarks>
internal sealed class UniformityDelegateReplay(UniformityState state, UniformitySolver solver, UniformityRegions regions)
{
    // Allocated by the first call, as most methods have none
    private ThreadVariance[] _collected = [];
    private ThreadVariance[] _node = [];

    /// <summary>Runs the bodies of <paramref name="call"/> and adds what they change to <paramref name="current"/>.</summary>
    public void Run(UniformityDelegateCall call, ThreadVariance[] current)
    {
        if (_collected.Length != current.Length)
        {
            _collected = new ThreadVariance[current.Length];
            _node = new ThreadVariance[current.Length];
        }

        current.AsSpan().CopyTo(_collected);
        foreach (var body in call.Bodies)
        {
            DefineParameters(body.Body);
        }

        bool changed;
        do
        {
            changed = false;
            foreach (var body in call.Bodies)
            {
                for (var node = body.First; node <= body.Last; node++)
                {
                    changed |= RunNode(node);
                }
            }
        } while (changed);

        foreach (var value in call.Writes)
        {
            current[value] |= _collected[value];
        }

        foreach (var value in call.Returned)
        {
            current[value] |= _collected[value];
        }

        AddToCarriers(call, current);
    }

    /// <summary>
    /// What the bodies of <paramref name="call"/> write differs between the threads that ran them and those that did
    /// not: <paramref name="reach"/> says how far that varies (<see cref="UniformityValueReader.GetDelegateReach"/>).
    /// </summary>
    public static void AddReach(UniformityDelegateCall call, ThreadVariance reach, ThreadVariance[] current)
    {
        foreach (var value in call.Writes)
        {
            current[value] |= reach;
        }
    }

    /// <summary>
    /// A variable that holds the delegates of <paramref name="call"/> reads as what their bodies return in
    /// <paramref name="current"/>.
    /// </summary>
    public static void AddToCarriers(UniformityDelegateCall call, ThreadVariance[] current)
    {
        foreach (var result in call.Results)
        {
            foreach (var carrier in call.Carriers)
            {
                current[carrier] |= current[result];
            }
        }
    }

    // What the call passes is not followed
    private void DefineParameters(SplicedBody body)
    {
        foreach (var parameter in body.Parameters)
        {
            if (state.Recorder.TryGetValue(parameter, out var index) && !solver.IsFixedAsUniform(index))
            {
                _collected[index] = ThreadVariance.Block;
            }
        }
    }

    private bool RunNode(int node)
    {
        _collected.AsSpan().CopyTo(_node);
        solver.RunEvents(node, _node, isReplay: true);
        if (state.Graph.Nodes[node] is { Condition: { } condition, Graph: { } graph } &&
            state.Successors[node].Length > 1)
        {
            // The threads that take different ways write different values
            var variance = state.Reader.Evaluate(condition, graph, _node);
            foreach (var value in regions.GetWrittenInRegion(node))
            {
                _node[value] |= variance;
            }

            // state.Region has the branches as they were where the body is spliced; the callers need them as they are here
            if (regions.HasDelegateCallInRegion(node))
            {
                state.DelegateReach |= variance;
            }
        }

        return UniformitySolver.Merge(_collected, _node);
    }
}
