namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The call graph of one compilation over constructed methods and its strongly connected components, found once
/// (Tarjan, with an explicit stack so that a chain of any length does not use up the stack of the compiler): a method
/// can call itself when it is in a component of two or more methods, or calls itself directly.
/// </summary>
/// <remarks>
/// <para>
/// A walk starts at the method that is asked about and settles every method it reaches; the answer of a settled method
/// never changes (all that it reaches is settled with it), so each method is expanded once however many ask. The edges
/// are the callees of <see cref="RecursionCycles"/>. A call that makes a new construction at every turn of a cycle of type
/// arguments (<see cref="GenericExpansion.GetExpandingCallees"/>) is not followed: it is an edge to the first method of
/// the walk's path that is a construction of the same definition, which closes the cycle of the definitions on it.
/// </para>
/// </remarks>
internal sealed class RecursionGraph(
    Compilation compilation,
    Func<IMethodSymbol, ImmutableArray<IMethodSymbol>> getCallees,
    Func<IMethodSymbol, FunctionStack> getStack)
{
    private readonly object _gate = new();
    private readonly Dictionary<IMethodSymbol, Node> _nodes = new(SymbolEqualityComparer.Default);
    private int _nextNumber;

    /// <summary>Whether <paramref name="method"/> can reach itself through the calls of its body.</summary>
    public bool IsRecursive(IMethodSymbol method)
    {
        lock (_gate)
        {
            return Settle(method).Recursive;
        }
    }

    /// <summary>
    /// The bytes that <paramref name="method"/>, or <paramref name="localFunction"/> in it, uses from its stack check to
    /// the next one: the deepest path through the functions that it calls and the next frame of the recursion.
    /// </summary>
    /// <remarks>
    /// The functions of one cycle count together: a C++ compiler can inline them into one frame.
    /// </remarks>
    public StackBytes GetBytesAfterCheck(IMethodSymbol method, IMethodSymbol? localFunction)
    {
        lock (_gate)
        {
            var node = Settle(method);
            GetEntryBytes(node);
            var stack = GetStack(node);
            var part = localFunction is null ? stack.Function : stack.Find(localFunction) ?? stack.Function;
            return GetBytesBelow(node, part) + part.Frame.AfterCheck;
        }
    }

    /// <summary>The bytes that a caller of <paramref name="method"/> has to leave for it until a stack check.</summary>
    public StackBytes GetEntryBytes(IMethodSymbol method)
    {
        lock (_gate)
        {
            return GetEntryBytes(Settle(method));
        }
    }

    /// <summary>The frames of <paramref name="method"/> and of its local functions.</summary>
    public FunctionStack GetStack(IMethodSymbol method)
    {
        lock (_gate)
        {
            return GetStack(Settle(method));
        }
    }

    /// <summary>
    /// The methods that <paramref name="start"/> reaches (itself first), in the order of a breadth-first walk, each with
    /// whether it can call itself.
    /// </summary>
    public (IMethodSymbol Method, bool Recursive)[] Reach(IMethodSymbol start)
    {
        lock (_gate)
        {
            var root = Settle(start);

            // The builder is the queue of the walk and its result: the node at index head is the next to expand
            var order = ImmutableArray.CreateBuilder<Node>();
            var visited = new HashSet<Node> { root };
            order.Add(root);
            for (var head = 0; head < order.Count; head++)
            {
                foreach (var next in order[head].Successors)
                {
                    if (visited.Add(next))
                    {
                        order.Add(next);
                    }
                }
            }

            var reached = new (IMethodSymbol Method, bool Recursive)[order.Count];
            for (var i = 0; i < reached.Length; i++)
            {
                reached[i] = (order[i].Method, order[i].Recursive);
            }

            return reached;
        }
    }

    private Node Settle(IMethodSymbol method)
    {
        try
        {
            var root = GetNode(method);
            if (!root.Settled)
            {
                Walk(root);
            }

            return root;
        }
        catch (Exception)
        {
            // [WHY] A walk stopped half way leaves methods on the stack without an answer; later questions would read
            // that state as finished, so it is dropped and the next question starts afresh
            _nodes.Clear();
            _nextNumber = 0;
            throw;
        }
    }

    // The bytes from the call of the node to the next stack check: its frame and the deepest chain under it, or for a
    // function that checks the stack itself the frames of its cycle. A walk with its own stack, as the one of Walk
    private StackBytes GetEntryBytes(Node start)
    {
        var frames = new Stack<Frame>();
        frames.Push(new Frame(start, 0));
        while (frames.Count > 0)
        {
            var frame = frames.Pop();
            var node = frame.Node;
            if (node.EntryBytes is not null)
            {
                continue;
            }

            if (frame.Next < node.Successors.Length)
            {
                frames.Push(new Frame(node, frame.Next + 1));
                var next = node.Successors[frame.Next];
                if (next.Component != node.Component && next.EntryBytes is null)
                {
                    frames.Push(new Frame(next, 0));
                }

                continue;
            }

            var function = GetStack(node).Function;
            node.EntryBytes = node.Recursive
                ? GetCycleBytes(node)
                : function.Frame.Bytes + GetBytesBelow(node, function);
        }

        return start.EntryBytes ?? default;
    }

    // What runs below the frame of part, the function of the node or a local function in it, until a stack check.
    // [WHY] MSVC can inline the local functions that one function calls into one frame, where they add up; on the managed
    // path only the deepest path of calls is on the stack. Every function called from outside the cycle of the node has
    // its entry bytes already
    private StackBytes GetBytesBelow(Node node, FunctionStack.Part part)
    {
        var callees = GetCalleeBytes(node, part, out var callsCycle).Native;
        foreach (var local in part.Reached)
        {
            callees = Math.Max(callees, GetCalleeBytes(node, local, out var localCallsCycle).Native);
            callsCycle |= localCallsCycle;
        }

        var native = callees + GetLocalFunctionBytes(part);
        if (callsCycle)
        {
            // The cycle counts the local functions of every function on it, so those that the function itself calls are
            // in it already
            var cycle = GetCycleBytes(node).Native;
            native = Math.Max(native, part == GetStack(node).Function ? cycle : cycle + GetLocalFunctionBytes(part));
        }

        return new StackBytes(native, GetManagedBelow(node, part));
    }

    private static long GetLocalFunctionBytes(FunctionStack.Part part)
    {
        var bytes = 0L;
        foreach (var local in part.Reached)
        {
            bytes += local.Frame.Bytes.Native;
        }

        return bytes;
    }

    private long GetManagedBelow(Node node, FunctionStack.Part part)
    {
        var below = GetCalleeBytes(node, part, out var callsCycle).Managed;
        if (callsCycle)
        {
            below = Math.Max(below, GetCycleBytes(node).Managed);
        }

        if (part.IsRecursive)
        {
            below = Math.Max(below, GetManagedCycleBytes(part));
        }

        foreach (var local in part.Calls)
        {
            if (!local.IsInCycleWith(part))
            {
                below = Math.Max(below, local.ManagedEntry ??= local.IsRecursive
                    ? GetManagedCycleBytes(local)
                    : local.Frame.Bytes.Managed + GetManagedBelow(node, local));
            }
        }

        return below;
    }

    private static long GetManagedCycleBytes(FunctionStack.Part part)
    {
        var bytes = 0L;
        foreach (var local in part.Reached)
        {
            if (local.IsInCycleWith(part))
            {
                bytes += local.Frame.AtCheck.Managed;
            }
        }

        return bytes;
    }

    // The largest amount that a function outside the cycle of the node uses until a stack check when part itself calls
    // it, and whether part calls a function on the cycle
    private static StackBytes GetCalleeBytes(Node node, FunctionStack.Part part, out bool callsCycle)
    {
        var bytes = default(StackBytes);
        callsCycle = false;
        foreach (var callee in part.Callees)
        {
            var target = GetSuccessor(node, callee);
            if (target.Component == node.Component)
            {
                callsCycle = true;
            }
            else
            {
                bytes = StackBytes.Max(bytes, target.EntryBytes ?? default);
            }
        }

        return bytes;
    }

    private static Node GetSuccessor(Node node, IMethodSymbol callee)
    {
        if (node.SuccessorOf is not { } successors)
        {
            successors = new Dictionary<IMethodSymbol, Node>(SymbolEqualityComparer.Default);
            for (var i = 0; i < node.Callees.Length; i++)
            {
                successors[node.Callees[i]] = node.Successors[i];
            }

            node.SuccessorOf = successors;
        }

        return successors[callee];
    }

    // The frames of the cycle up to the check of each function, with the local functions that a C++ compiler can inline
    // into them: the stackalloc of the managed path runs after the check, and the check of the function that runs it asks
    // for it
    private StackBytes GetCycleBytes(Node node)
    {
        var bytes = default(StackBytes);
        foreach (var member in node.Component)
        {
            var function = GetStack(member).Function;
            bytes += function.Frame.AtCheck + new StackBytes(GetLocalFunctionBytes(function), 0);
        }

        return bytes;
    }

    private FunctionStack GetStack(Node node) => node.Stack ??= getStack(node.Method);

    private Node GetNode(IMethodSymbol method)
    {
        if (!_nodes.TryGetValue(method, out var node))
        {
            node = new Node(method);
            _nodes.Add(method, node);
        }

        return node;
    }

    private void Walk(Node root)
    {
        var frames = new Stack<Frame>();
        var component = new Stack<Node>();
        var path = new Dictionary<IMethodSymbol, PathEntry>(SymbolEqualityComparer.Default);
        Enter(root, frames, component, path);
        while (frames.Count > 0)
        {
            var frame = frames.Pop();
            var node = frame.Node;
            if (frame.Next < node.Callees.Length)
            {
                frames.Push(new Frame(node, frame.Next + 1));
                var target = GetTarget(node, node.Callees[frame.Next], path);
                node.Successors[frame.Next] = target;
                if (target == node)
                {
                    node.CallsItself = true;
                }

                if (target.Number < 0)
                {
                    Enter(target, frames, component, path);
                }
                else if (target.OnStack)
                {
                    node.Low = Math.Min(node.Low, target.Number);
                }

                continue;
            }

            Leave(node, path);
            if (frames.Count > 0)
            {
                var parent = frames.Peek().Node;
                parent.Low = Math.Min(parent.Low, node.Low);
            }

            if (node.Low == node.Number)
            {
                SettleComponent(node, component);
            }
        }
    }

    private void Enter(Node node, Stack<Frame> frames, Stack<Node> component,
        Dictionary<IMethodSymbol, PathEntry> path)
    {
        node.Number = node.Low = _nextNumber++;
        node.OnStack = true;
        node.Callees = getCallees(node.Method);
        node.Successors = new Node[node.Callees.Length];
        component.Push(node);
        frames.Push(new Frame(node, 0));

        // Only a definition with type parameters can be on a cycle that makes a new construction at every turn
        var definition = GenericExpansion.GetCanonicalDefinition(node.Method);
        if (definition.IsGenericMethod || definition.ContainingType is { IsGenericType: true })
        {
            node.Definition = definition;
            node.Expanding = GenericExpansion.GetExpandingCallees(definition, compilation);
            path[definition] = path.TryGetValue(definition, out var entry)
                ? entry with { Count = entry.Count + 1 }
                : new PathEntry(node, 1);
        }
    }

    private static void Leave(Node node, Dictionary<IMethodSymbol, PathEntry> path)
    {
        if (node.Definition is not { } definition)
        {
            return;
        }

        var entry = path[definition];
        if (entry.Count == 1)
        {
            path.Remove(definition);
        }
        else
        {
            path[definition] = entry with { Count = entry.Count - 1 };
        }
    }

    // The node an edge of the walk goes to: the callee, or for a call that makes a new construction at every turn of a
    // cycle of type arguments, the first method of the path that is a construction of the same definition
    private Node GetTarget(Node caller, IMethodSymbol callee, Dictionary<IMethodSymbol, PathEntry> path)
    {
        if (caller.Expanding.Length > 0)
        {
            var definition = GenericExpansion.GetCanonicalDefinition(callee);
            if (path.TryGetValue(definition, out var entry) && Contains(caller.Expanding, definition))
            {
                return entry.First;
            }
        }

        return GetNode(callee);
    }

    private static bool Contains(ImmutableArray<IMethodSymbol> methods, IMethodSymbol method)
    {
        foreach (var candidate in methods)
        {
            if (candidate.IsEqualTo(method))
            {
                return true;
            }
        }

        return false;
    }

    private static void SettleComponent(Node top, Stack<Node> component)
    {
        // The component is the nodes above top on the stack and top itself: more than one when top is not the first out
        var recursive = component.Peek() != top || top.CallsItself;
        var members = new List<Node>();
        Node member;
        do
        {
            member = component.Pop();
            member.OnStack = false;
            member.Recursive = recursive;
            member.Settled = true;
            member.Component = members;
            members.Add(member);
        }
        while (member != top);
    }

    private readonly record struct Frame(Node Node, int Next);

    private readonly record struct PathEntry(Node First, int Count);

    private sealed class Node(IMethodSymbol method)
    {
        public IMethodSymbol Method { get; } = method;

        public int Number { get; set; } = -1;

        public int Low { get; set; }

        public bool OnStack { get; set; }

        public bool Settled { get; set; }

        public bool Recursive { get; set; }

        public bool CallsItself { get; set; }

        public ImmutableArray<IMethodSymbol> Callees { get; set; } = ImmutableArray<IMethodSymbol>.Empty;

        public ImmutableArray<IMethodSymbol> Expanding { get; set; } = ImmutableArray<IMethodSymbol>.Empty;

        public IMethodSymbol? Definition { get; set; }

        public Node[] Successors { get; set; } = [];

        // The nodes of the strongly connected component of the node, itself included; one list for all of them
        public List<Node> Component { get; set; } = [];

        public FunctionStack? Stack { get; set; }

        // The successor of each callee; null until it is asked for
        public Dictionary<IMethodSymbol, Node>? SuccessorOf { get; set; }

        // Null until GetEntryBytes has found it
        public StackBytes? EntryBytes { get; set; }
    }
}
