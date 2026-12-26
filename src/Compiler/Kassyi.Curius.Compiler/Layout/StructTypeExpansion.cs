namespace Kassyi.Curius.Compiler.Layout;

/// <summary>
/// Which struct definitions have members whose types name an endless row of constructions
/// (<c>V&lt;T&gt; { V&lt;V&lt;T&gt;&gt;[] Next; }</c>), decided as ECMA-335 II.9.2 decides it for base types and
/// <see cref="Analysis.GenericExpansion"/> for calls.
/// </summary>
/// <remarks>
/// The nodes are the type parameters of the definitions (those of the enclosing types included). A member type that names
/// <c>C&lt;..., A, ...&gt;</c> adds an edge from each type parameter in <c>A</c> to the type parameter of <c>C</c> that
/// <c>A</c> is for; the edge is expansive unless <c>A</c> is the type parameter itself. The constructions are endless only
/// when an expansive edge lies on a cycle. A walk that stops at the second construction of such a definition and keeps a
/// set of the structs it has met therefore ends, and searches every construction of every other definition.
/// </remarks>
internal static class StructTypeExpansion
{
    private static readonly ConditionalWeakTable<INamedTypeSymbol, Answer> s_answers = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, Answer> s_answersWithTypeArguments = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, Answer> s_answersThroughInterfaces = new();

    // What the walk whose end is asked about follows from a struct
    private enum WalkKind
    {
        // The types of its members, with the type arguments that a member uses
        UsedMembers,

        // The types of its members, with every type argument
        EveryArgument,

        // The structs in the type arguments of its interfaces
        Interfaces
    }

    private sealed record Answer(ISymbol? Member);

    /// <summary>
    /// Whether the C++ definitions that <paramref name="definition"/> needs never end: its fields (through arrays, views,
    /// nullables and pointers) and the accessors that it defines name larger and larger constructions.
    /// </summary>
    public static bool IsEndless(INamedTypeSymbol definition) => FindMember(definition) is not null;

    /// <summary>
    /// As <see cref="IsEndless"/>, for a walk that also follows a type argument that no member uses (the argument of
    /// <c>Tag&lt;V&lt;V&lt;T&gt;&gt;&gt;</c> for an empty <c>Tag&lt;T&gt;</c>).
    /// </summary>
    public static bool IsEndlessThroughTypeArguments(INamedTypeSymbol definition) =>
        s_answersWithTypeArguments.GetValue(definition.OriginalDefinition,
            static d => new Answer(new Graph(WalkKind.EveryArgument).Find(d))).Member is not null;

    /// <summary>
    /// Whether <paramref name="type"/> is, or names in its type arguments (those of structs at any depth), a struct whose
    /// interfaces name larger and larger constructions of it: <c>W&lt;T&gt; : I&lt;W&lt;W&lt;T&gt;&gt;&gt;</c>. .NET
    /// refuses to load such a struct (ECMA-335 II.9.2). A walk from a type to the structs in its type arguments and to
    /// their interfaces ends when it stops at these types, and only a walk without an end meets one.
    /// </summary>
    public static bool NamesEndlessThroughInterfaces(INamedTypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Struct &&
            s_answersThroughInterfaces.GetValue(type.OriginalDefinition,
                static d => new Answer(new Graph(WalkKind.Interfaces).Find(d))).Member is not null)
        {
            return true;
        }

        for (var current = type; current != null; current = current.ContainingType)
        {
            foreach (var argument in current.TypeArguments)
            {
                if (argument is INamedTypeSymbol { TypeKind: TypeKind.Struct } named && NamesEndlessThroughInterfaces(named))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The member whose type makes the larger construction, or <see langword="null"/> when they end.</summary>
    public static ISymbol? FindMember(INamedTypeSymbol definition) =>
        s_answers.GetValue(definition.OriginalDefinition,
            static d => new Answer(new Graph(WalkKind.UsedMembers).Find(d))).Member;

    /// <summary>
    /// Whether <paramref name="type"/> is, or holds at any depth, a construction of a struct whose constructions never
    /// end. The launcher has no name for all of them, so a kernel that takes one is not launched.
    /// </summary>
    public static bool HoldsEndless(ITypeSymbol type) =>
        HoldsEndless(type, new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default));

    // The walk ends: it stops at the first endless definition, and every other definition has finitely many constructions
    private static bool HoldsEndless(ITypeSymbol type, HashSet<INamedTypeSymbol> visited)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return HoldsEndless(array.ElementType, visited);
            case IPointerTypeSymbol pointer:
                return HoldsEndless(pointer.PointedAtType, visited);
            case INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None or SpecialType.System_Nullable_T } named
                when visited.Add(named):
                if (IsEndless(named.OriginalDefinition))
                {
                    return true;
                }

                // A BCL struct (Memory<T>, a tuple) holds what its type arguments name; the type argument of a user struct
                // is held only where a field names it, and one that no field names may grow without an end
                if (named.ContainingNamespace.IsSystemOrNumerics())
                {
                    foreach (var argument in named.TypeArguments)
                    {
                        if (HoldsEndless(argument, visited))
                        {
                            return true;
                        }
                    }

                    return false;
                }

                foreach (var member in named.GetMembers())
                {
                    if (member is IFieldSymbol { IsStatic: false, IsConst: false } field &&
                        HoldsEndless(field.Type, visited))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    private readonly record struct Edge(ITypeParameterSymbol From, ITypeParameterSymbol To, bool IsExpansive, ISymbol Member);

    // The closed walks through one type parameter: what it reaches, and what reaches it
    private readonly record struct Cycles(HashSet<ITypeParameterSymbol> After, HashSet<ITypeParameterSymbol> Before)
    {
        public bool Contains(Edge edge) => After.Contains(edge.From) && Before.Contains(edge.To);
    }

    private sealed class Graph(WalkKind walk)
    {
        private readonly ImmutableArray<Edge>.Builder _edges = ImmutableArray.CreateBuilder<Edge>();
        private readonly HashSet<INamedTypeSymbol> _searched = new(SymbolEqualityComparer.Default);
        private readonly Queue<INamedTypeSymbol> _pending = new();

        // The type parameters that a member type uses as (a part of) itself, and the arguments that wait for that
        private readonly HashSet<ITypeParameterSymbol> _used = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeParameterSymbol, ImmutableArray<(ITypeSymbol Type, ISymbol Member)>.Builder> _waiting =
            new(SymbolEqualityComparer.Default);

        public ISymbol? Find(INamedTypeSymbol definition)
        {
            var ownBuilder = ImmutableArray.CreateBuilder<ITypeParameterSymbol>();
            for (var current = definition; current != null; current = current.ContainingType)
            {
                ownBuilder.AddRange(current.TypeParameters);
            }

            if (ownBuilder.Count == 0)
            {
                return null;
            }

            var own = ownBuilder.ToImmutable();

            Collect(definition);
            ISymbol? found = null;
            var cycles = ImmutableArray<Cycles>.Empty;
            foreach (var edge in _edges)
            {
                if (!edge.IsExpansive)
                {
                    continue;
                }

                if (cycles.IsEmpty)
                {
                    cycles = FindCycles(own);
                }

                if (cycles.AsStackEnumerable().Any(edge, static (through, on) => through.Contains(on)))
                {
                    if (SymbolEqualityComparer.Default.Equals(edge.Member.ContainingType, definition))
                    {
                        return edge.Member;
                    }

                    found ??= edge.Member;
                }
            }

            return found;
        }

        // The closed walks through each type parameter of the definition
        // [WHY] Two searches for each of them, and none for each edge: a long chain of definitions has many edges, and
        // the question is asked about each definition of it
        private ImmutableArray<Cycles> FindCycles(ImmutableArray<ITypeParameterSymbol> own)
        {
            var next = new Dictionary<ITypeParameterSymbol, ImmutableArray<ITypeParameterSymbol>.Builder>(
                SymbolEqualityComparer.Default);
            var previous = new Dictionary<ITypeParameterSymbol, ImmutableArray<ITypeParameterSymbol>.Builder>(
                SymbolEqualityComparer.Default);
            foreach (var edge in _edges)
            {
                AddNeighbor(next, edge.From, edge.To);
                AddNeighbor(previous, edge.To, edge.From);
            }

            var cycles = ImmutableArray.CreateBuilder<Cycles>(own.Length);
            foreach (var parameter in own)
            {
                cycles.Add(new Cycles(Reach(parameter, next), Reach(parameter, previous)));
            }

            return cycles.MoveToImmutable();
        }

        private static void AddNeighbor(
            Dictionary<ITypeParameterSymbol, ImmutableArray<ITypeParameterSymbol>.Builder> neighbors,
            ITypeParameterSymbol parameter, ITypeParameterSymbol neighbor)
        {
            if (!neighbors.TryGetValue(parameter, out var ofParameter))
            {
                ofParameter = ImmutableArray.CreateBuilder<ITypeParameterSymbol>();
                neighbors.Add(parameter, ofParameter);
            }

            ofParameter.Add(neighbor);
        }

        private static HashSet<ITypeParameterSymbol> Reach(ITypeParameterSymbol start,
            Dictionary<ITypeParameterSymbol, ImmutableArray<ITypeParameterSymbol>.Builder> neighbors)
        {
            var reached = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default) { start };
            var pending = new Stack<ITypeParameterSymbol>();
            pending.Push(start);
            while (pending.Count > 0)
            {
                if (!neighbors.TryGetValue(pending.Pop(), out var ofNode))
                {
                    continue;
                }

                foreach (var neighbor in ofNode)
                {
                    if (reached.Add(neighbor))
                    {
                        pending.Push(neighbor);
                    }
                }
            }

            return reached;
        }

        private void Collect(INamedTypeSymbol definition)
        {
            _searched.Add(definition);
            _pending.Enqueue(definition);
            while (_pending.Count > 0)
            {
                var next = _pending.Dequeue();
                if (walk == WalkKind.Interfaces)
                {
                    foreach (var implemented in next.AllInterfaces)
                    {
                        AddNamed(implemented, implemented);
                    }

                    continue;
                }

                foreach (var member in next.GetMembers())
                {
                    switch (member)
                    {
                        case IFieldSymbol { IsStatic: false, IsConst: false } field:
                            AddType(field.Type, field.AssociatedSymbol ?? field);
                            break;
                        case IPropertySymbol { IsStatic: false } property
                            when walk == WalkKind.EveryArgument || StructAbiMembers.HasAccessorFunctions(property) ||
                                 IndexerAccessorCall.HasAccessorFunctions(property):
                            AddType(property.Type, property);
                            foreach (var parameter in property.Parameters)
                            {
                                AddType(parameter.Type, parameter);
                            }

                            break;
                    }
                }
            }
        }

        private void AddType(ITypeSymbol type, ISymbol member)
        {
            switch (type)
            {
                case IArrayTypeSymbol array when walk != WalkKind.Interfaces:
                    AddType(array.ElementType, member);
                    break;
                case IPointerTypeSymbol pointer:
                    AddType(pointer.PointedAtType, member);
                    break;
                case ITypeParameterSymbol parameter when _used.Add(parameter):
                    if (_waiting.TryGetValue(parameter, out var arguments))
                    {
                        _waiting.Remove(parameter);
                        foreach (var (argument, at) in arguments)
                        {
                            AddType(argument, at);
                        }
                    }

                    break;
                // A walk over every type argument also enters those of a delegate or a class
                case INamedTypeSymbol named when walk == WalkKind.EveryArgument || named.TypeKind == TypeKind.Struct:
                    AddNamed(named, member);
                    break;
            }
        }

        private void AddNamed(INamedTypeSymbol named, ISymbol member)
        {
            var isSystem = named.ContainingNamespace.IsSystemOrNumerics();
            for (var current = named; current != null; current = current.ContainingType)
            {
                for (var i = 0; i < current.TypeArguments.Length; i++)
                {
                    var argument = current.TypeArguments[i];
                    var parameter = current.OriginalDefinition.TypeParameters[i];
                    AddEdges(argument, parameter, member);
                    // A BCL struct (Memory<T>, Nullable<T>, a tuple) holds what its type arguments name
                    if (walk != WalkKind.UsedMembers || isSystem || _used.Contains(parameter))
                    {
                        AddType(argument, member);
                    }
                    else if (_waiting.TryGetValue(parameter, out var waiting))
                    {
                        waiting.Add((argument, member));
                    }
                    else
                    {
                        var queued = ImmutableArray.CreateBuilder<(ITypeSymbol Type, ISymbol Member)>();
                        queued.Add((argument, member));
                        _waiting.Add(parameter, queued);
                    }
                }
            }

            if ((!isSystem || walk == WalkKind.Interfaces) && named.TypeKind == TypeKind.Struct && _searched.Add(named.OriginalDefinition))
            {
                _pending.Enqueue(named.OriginalDefinition);
            }
        }

        private void AddEdges(ITypeSymbol argument, ITypeParameterSymbol to, ISymbol member)
        {
            if (argument is ITypeParameterSymbol parameter)
            {
                _edges.Add(new Edge(parameter, to, false, member));
                return;
            }

            var inside = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
            AddInside(argument, inside);
            foreach (var from in inside)
            {
                _edges.Add(new Edge(from, to, true, member));
            }
        }

        private static void AddInside(ITypeSymbol type, HashSet<ITypeParameterSymbol> parameters)
        {
            switch (type)
            {
                case ITypeParameterSymbol parameter:
                    parameters.Add(parameter);
                    break;
                case IArrayTypeSymbol array:
                    AddInside(array.ElementType, parameters);
                    break;
                case IPointerTypeSymbol pointer:
                    AddInside(pointer.PointedAtType, parameters);
                    break;
                case INamedTypeSymbol named:
                    for (var current = named; current != null; current = current.ContainingType)
                    {
                        foreach (var argument in current.TypeArguments)
                        {
                            AddInside(argument, parameters);
                        }
                    }

                    break;
            }
        }
    }
}
