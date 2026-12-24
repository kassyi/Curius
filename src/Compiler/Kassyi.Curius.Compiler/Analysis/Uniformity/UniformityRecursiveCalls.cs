using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The recursive calls of the local functions of a <see cref="SplicedFlowGraph"/>. The body is not spliced at such a
/// call, so what the call writes to the variables that the function captures is thread-variant after it.
/// </summary>
/// <param name="nodes">The recorded nodes of the graph.</param>
/// <param name="values">The value indices of the graph.</param>
/// <param name="delegateCalls">The bodies of the graph and what they write.</param>
internal sealed class UniformityRecursiveCalls(ImmutableArray<UniformityNode>.Builder nodes, UniformityValues values,
    UniformityDelegateCalls delegateCalls)
{
    private readonly ImmutableArray<RecursiveCall>.Builder _calls = ImmutableArray.CreateBuilder<RecursiveCall>();

    /// <summary>
    /// Records that <paramref name="call"/> at <paramref name="node"/> calls <paramref name="function"/> from inside its
    /// own body.
    /// </summary>
    public void Add(IInvocationOperation call, SyntaxNode function, int node) =>
        _calls.Add(new RecursiveCall(call, function, node, nodes[node].Events.Count));

    /// <summary>
    /// Defines what each call may change as thread-variant where it returns, once the writes of the graph are resolved.
    /// </summary>
    public void Complete()
    {
        // The last call first: an event inserted into a node moves the later ones of that node
        for (var i = _calls.Count - 1; i >= 0; i--)
        {
            var call = _calls[i];
            var node = nodes[call.Node];
            foreach (var value in GetChanged(call))
            {
                UniformityWrites.AddWritten(node, value);
                node.Events.Insert(call.Position, new UniformityEvent(UniformityEventKind.Define, null, null, null,
                    value, ThreadVariance.Block));
            }
        }

        _calls.Clear();
    }

    // The captured variables. Of two functions that call each other, a call can be recursive in one splice and spliced in
    // another, which gave it a result and gave the parameters their values: neither holds what this call returns
    private HashSet<int> GetChanged(RecursiveCall recursive)
    {
        var changed = delegateCalls.GetOuterWrites(recursive.Function, recursive.Node);
        if (!values.TryGetResult(recursive.Call.Syntax, out var result))
        {
            return changed;
        }

        changed.Add(result);
        foreach (var parameter in recursive.Call.TargetMethod.OriginalDefinition.Parameters)
        {
            if (parameter.RefKind is RefKind.Ref or RefKind.Out && values.TryGetValue(parameter, out var index))
            {
                changed.Add(index);
            }
        }

        return changed;
    }

    private readonly record struct RecursiveCall(IInvocationOperation Call, SyntaxNode Function, int Node, int Position);
}
