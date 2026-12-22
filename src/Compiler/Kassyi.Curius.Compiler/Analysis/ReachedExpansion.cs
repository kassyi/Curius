namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether the code that one method reaches makes a new construction at every turn of a cycle, decided over the methods
/// that are reached and not, as <see cref="GenericExpansion"/> does, over every member of their types.
/// </summary>
/// <remarks>
/// [WHY] <see cref="GenericExpansion"/> has one node for each type parameter, which all members of its type share, so a
/// member that nothing calls closes a cycle for the others: <c>G&lt;T&gt;.operator true</c> testing
/// <c>H&lt;Wrap&lt;T&gt;&gt;</c> is finite even when the unused <c>H&lt;U&gt;.operator false</c> names <c>G&lt;U&gt;</c>.
/// Here a node is a type parameter in one method. A call of a member of a struct also reaches the members that the
/// definition of the struct writes, called or not, because the definition of that construction is written then.
/// </remarks>
internal static class ReachedExpansion
{
    /// <summary>
    /// Whether <paramref name="root"/>, or a method it reaches, calls through an expansive edge on a cycle.
    /// <paramref name="isWrittenWithStruct"/> tells the members of a struct that its definition writes whether or not
    /// they are called.
    /// </summary>
    public static bool ReachesExpansiveCycle(IMethodSymbol root, Compilation compilation,
        Func<IMethodSymbol, bool> isWrittenWithStruct)
    {
        var successors = new Dictionary<Node, ImmutableArray<Node>.Builder>();
        ImmutableArray<(Node From, Node To)>.Builder? expansive = null;
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var pending = new Stack<IMethodSymbol>();
        PushReached(GenericExpansion.GetCanonicalDefinition(root), compilation, isWrittenWithStruct, pending);
        while (pending.Count > 0)
        {
            var method = pending.Pop();
            if (!visited.Add(method))
            {
                continue;
            }

            foreach (var callee in DirectCallees.GetWrittenCallees(method, compilation))
            {
                PushReached(GenericExpansion.GetCanonicalDefinition(callee), compilation, isWrittenWithStruct, pending);
            }

            foreach (var edge in GenericExpansion.GetEdges(method, compilation))
            {
                var from = new Node(method, edge.From);
                foreach (var target in GetTargets(edge, compilation, isWrittenWithStruct))
                {
                    var to = new Node(target, edge.To);
                    pending.Push(target);
                    AddSuccessor(successors, from, to);
                    if (edge.Expansive)
                    {
                        (expansive ??= ImmutableArray.CreateBuilder<(Node From, Node To)>()).Add((from, to));
                    }
                }
            }
        }

        if (expansive is null)
        {
            return false;
        }

        for (var i = 0; i < expansive.Count; i++)
        {
            if (Reaches(successors, expansive[i].To, expansive[i].From))
            {
                return true;
            }
        }

        return false;
    }

    private static void PushReached(IMethodSymbol method, Compilation compilation,
        Func<IMethodSymbol, bool> isWrittenWithStruct, Stack<IMethodSymbol> pending)
    {
        pending.Push(method);
        foreach (var member in GetWrittenMembers(method, compilation, isWrittenWithStruct))
        {
            pending.Push(member);
        }
    }

    // The methods that run, or are written, with the type argument for edge.To
    private static IEnumerable<IMethodSymbol> GetTargets(GenericExpansion.TypeParameterEdge edge,
        Compilation compilation, Func<IMethodSymbol, bool> isWrittenWithStruct)
    {
        yield return edge.Target;

        // A type parameter of the method itself is in no other method
        if (edge.To.DeclaringMethod is not null)
        {
            yield break;
        }

        // [WHY] The callee may reach any member of the argument through an interface, a truth operator included
        var members = edge.ThroughArgument
            ? GenericExpansion.GetMethods(edge.Target.ContainingType, compilation)
            : GetWrittenMembers(edge.Target, compilation, isWrittenWithStruct);
        foreach (var member in members)
        {
            yield return member;
        }
    }

    private static IEnumerable<IMethodSymbol> GetWrittenMembers(IMethodSymbol method, Compilation compilation,
        Func<IMethodSymbol, bool> isWrittenWithStruct)
    {
        if (method.ContainingType is not { TypeKind: TypeKind.Struct } type)
        {
            yield break;
        }

        foreach (var member in GenericExpansion.GetMethods(type, compilation))
        {
            if (isWrittenWithStruct(member))
            {
                yield return member;
            }
        }
    }

    private static void AddSuccessor(Dictionary<Node, ImmutableArray<Node>.Builder> successors, Node from, Node to)
    {
        if (!successors.TryGetValue(from, out var list))
        {
            successors.Add(from, list = ImmutableArray.CreateBuilder<Node>());
        }

        list.Add(to);
    }

    private static bool Reaches(Dictionary<Node, ImmutableArray<Node>.Builder> successors, Node start, Node goal)
    {
        var seen = new HashSet<Node> { start };
        var pending = new Stack<Node>();
        pending.Push(start);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.Equals(goal))
            {
                return true;
            }

            if (!successors.TryGetValue(node, out var next))
            {
                continue;
            }

            for (var i = 0; i < next.Count; i++)
            {
                if (seen.Add(next[i]))
                {
                    pending.Push(next[i]);
                }
            }
        }

        return false;
    }

    // A type parameter in the body of one method
    private readonly struct Node(IMethodSymbol method, ITypeParameterSymbol parameter) : IEquatable<Node>
    {
        private readonly IMethodSymbol _method = method;
        private readonly ITypeParameterSymbol _parameter = parameter;

        public bool Equals(Node other) =>
            _method.IsEqualTo(other._method) && _parameter.IsEqualTo(other._parameter);

        public override bool Equals(object? obj) => obj is Node other && Equals(other);

        public override int GetHashCode() =>
            (SymbolEqualityComparer.Default.GetHashCode(_method) * 397) ^
            SymbolEqualityComparer.Default.GetHashCode(_parameter);
    }
}
