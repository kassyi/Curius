using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Which calls of a generic definition make a new construction at every turn of a cycle (polymorphic recursion, such as
/// <c>Deep&lt;T&gt;</c> creating <c>Deep&lt;Wrap&lt;T&gt;&gt;</c>), decided as ECMA-335 II.9.2 decides whether a set of
/// generic instantiations is finite.
/// </summary>
/// <remarks>
/// <para>
/// The nodes of the graph are type parameters (a method's own and those of the types that contain it). A call written
/// in a definition's body adds an edge from each type parameter <c>P</c> that occurs in a type argument to the callee's
/// type parameter <c>Q</c> that the argument is for; the edge is expansive when <c>P</c> sits inside another type there
/// (<c>Wrap&lt;P&gt;</c>), not when the argument is <c>P</c> itself. A type argument passed for a type parameter
/// that the callee creates with <c>new Q()</c>, or reaches a member of an interface through (<c>default(Q).Value</c>),
/// itself or through the type parameters it passes it on to, runs a member of that type as well, which adds the edges
/// of a call of it in the caller. Of the ordinary methods of the type, only the ones that implement a reached member
/// count: another one (a method that only host code runs) would close a cycle that the device never goes through, and
/// the walks would stop before a barrier behind it.
/// </para>
/// <para>
/// The instantiations are infinite only when an expansive edge lies on a cycle: when both of its ends are in one
/// strongly connected component, found once per compilation (Tarjan). A constant argument
/// (<c>C&lt;Wrap&lt;int&gt;&gt;</c>) adds no edge, and an expansive edge that no path brings back
/// (<c>D&lt;T&gt;</c> creating <c>E&lt;int&gt;</c>, which creates <c>D&lt;Wrap&lt;U&gt;&gt;</c>) is finite.
/// <see cref="DeviceFunctionReach"/> stops its walk only on such a cycle, and a program with one cannot be emitted
/// anyway (#2199).
/// </para>
/// </remarks>
internal static class GenericExpansion
{
    // [WHY] Every kernel's walk asks for the same definitions: the edges of each definition, the methods of each type,
    // the type parameters each definition creates or reaches members through, how each type parameter is used and the
    // expanding callees are found once per compilation
    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<TypeParameterEdge>> s_edges = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<IMethodSymbol>> s_expanding = new();

    private static readonly PerCompilationSymbolCache<INamedTypeSymbol, ImmutableArray<IMethodSymbol>> s_methods =
        new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol,
        ImmutableArray<(ITypeParameterSymbol Parameter, TypeParameterUse Use, IMethodSymbol? Member)>> s_used = new();

    private static readonly PerCompilationSymbolCache<ITypeParameterSymbol, TypeArgumentUse> s_use = new();

    private static readonly ConditionalWeakTable<Compilation, Components> s_components = new();

    /// <summary>
    /// The canonical unconstructed defining declaration of <paramref name="method"/> (unreducing extension methods
    /// and mapping partial implementing parts to their defining part).
    /// </summary>
    internal static IMethodSymbol GetCanonicalDefinition(IMethodSymbol method)
    {
        var definition = DeviceFunctionEffects.GetDefinition(method);
        return definition.PartialDefinitionPart ?? definition;
    }

    private static ITypeParameterSymbol GetCanonicalTypeParameter(ITypeParameterSymbol parameter)
    {
        var original = parameter.OriginalDefinition;
        if (original.DeclaringMethod is { } declaringMethod)
        {
            var canonicalMethod = GetCanonicalDefinition(declaringMethod);
            if (!canonicalMethod.IsEqualTo(declaringMethod) &&
                original.Ordinal < canonicalMethod.TypeParameters.Length)
            {
                return canonicalMethod.TypeParameters[original.Ordinal];
            }
        }

        return original;
    }

    /// <summary>
    /// The definitions that <paramref name="definition"/> calls through an expansive edge on a cycle of the type
    /// parameters: the calls that make a new construction at every turn.
    /// </summary>
    public static ImmutableArray<IMethodSymbol> GetExpandingCallees(IMethodSymbol definition,
        Compilation compilation) =>
        s_expanding.For(compilation).GetOrAdd(GetCanonicalDefinition(definition), d =>
        {
            var components = s_components.GetValue(compilation, static c => new Components(c));
            var expanding = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            GetEdges(d, compilation)
                .AsStackEnumerable()
                .Where((Graph: components, Method: d, Compilation: compilation), static (edge, state) => edge.Expansive &&
                    GetTargets(edge, state.Compilation)
                        .AsStackEnumerable()
                        .Any((state.Graph, From: GetNode(state.Method, edge.From)),
                            static (target, own) => own.Graph.AreOnCycle(own.From, target)))
                .Select(static edge => edge.Callee)
                .AddTo(expanding);
            return expanding.ToImmutableArray();
        });

    /// <summary>
    /// Whether a member of <paramref name="owner"/> creates, through an expansive edge on a cycle of the type
    /// parameters (<see cref="GetExpandingCallees"/>), a member of the definition of <paramref name="created"/>: the
    /// creation of <c>Deep&lt;Wrap&lt;T&gt;&gt;</c> in the constructor of <c>Deep&lt;T&gt;</c>, which makes a larger
    /// construction each time it runs. A creation with a constant type argument is not one.
    /// <paramref name="isRelevant"/> limits the members that count (the bodies that the device definition of the struct
    /// emits, not a host-only method that happens to recurse).
    /// </summary>
    public static bool IsExpandingCreation(INamedTypeSymbol owner, INamedTypeSymbol created, Compilation compilation,
        Func<IMethodSymbol, bool>? isRelevant = null)
    {
        var createdDefinition = created.OriginalDefinition;
        foreach (var method in GetMethods(owner, compilation))
        {
            if (isRelevant != null && !isRelevant(method))
            {
                continue;
            }

            foreach (var callee in GetExpandingCallees(method, compilation))
            {
                if (SymbolEqualityComparer.Default.Equals(callee.ContainingType.OriginalDefinition, createdDefinition))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // How a generic body runs code of a type argument
    [Flags]
    private enum TypeParameterUse
    {
        None = 0,

        // new Q(): the parameterless constructor of the argument, when it declares one
        Created = 1,

        // A member of an interface reached through Q: the argument's implementation of it
        Reached = 2,
    }

    // The uses of one type parameter, and the definitions of the ordinary interface methods that it is reached for
    private readonly record struct TypeArgumentUse(TypeParameterUse Kinds, ImmutableArray<IMethodSymbol> Members);

    // A call that adds edges: Call as written (or the constructor of a type argument), the callee that the walk takes it
    // as a call of, and with ThroughArgument the interface methods that the callee calls on the type argument
    private readonly record struct CallSite(
        IMethodSymbol Call,
        IMethodSymbol Callee,
        bool ThroughArgument,
        ImmutableArray<IMethodSymbol> ReachedMembers);

    /// <summary>
    /// One edge of the graph: the type parameter <paramref name="From"/> occurs in the argument for
    /// <paramref name="To"/> in a call that the walk takes as a call of <paramref name="Callee"/>.
    /// <paramref name="Target"/> is the definition that has <paramref name="To"/>: the callee, or with
    /// <paramref name="ThroughArgument"/> the constructor of a type argument, which the callee runs through
    /// <c>new Q()</c> or whose type it reaches an interface member of. <paramref name="ReachedMembers"/> are the
    /// definitions of the ordinary interface methods that the callee calls on that type.
    /// </summary>
    internal readonly record struct TypeParameterEdge(
        ITypeParameterSymbol From,
        ITypeParameterSymbol To,
        bool Expansive,
        IMethodSymbol Callee,
        IMethodSymbol Target,
        bool ThroughArgument,
        ImmutableArray<IMethodSymbol> ReachedMembers);

    /// <summary>
    /// The edges of the calls written in the bodies of <paramref name="definition"/>, with the parameterless constructor
    /// calls that a callee's <c>new Q()</c> makes of the arguments passed for <c>Q</c>.
    /// </summary>
    internal static ImmutableArray<TypeParameterEdge> GetEdges(IMethodSymbol definition, Compilation compilation) =>
        s_edges.For(compilation).GetOrAdd(GetCanonicalDefinition(definition), d =>
        {
            var edges = ImmutableArray.CreateBuilder<TypeParameterEdge>();
            var pending = new Stack<CallSite>();
            DirectCallees.GetWrittenCallees(d, compilation)
                .AsStackEnumerable()
                .Do(pending, static (call, stack) => stack.Push(
                    new CallSite(call, GetCanonicalDefinition(call), false, ImmutableArray<IMethodSymbol>.Empty)));
            while (pending.Count > 0)
            {
                AddCallEdges(pending.Pop(), compilation, edges, pending);
            }

            return edges.ToImmutable();
        });

    // The edges of one call, taken as a call of callee; a constructor that the call runs through new Q() is pushed as
    // part of the same call (its type arguments are parts of this call's, so the pushing ends)
    private static void AddCallEdges(CallSite site, Compilation compilation,
        ImmutableArray<TypeParameterEdge>.Builder edges, Stack<CallSite> pending)
    {
        var (call, callee, throughArgument, reachedMembers) = site;
        var arguments = GetTypeArguments(call);
        var target = GetCanonicalDefinition(call);
        var parameters = GetTypeParameters(target);
        var occurring = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
        for (var i = 0; i < arguments.Length && i < parameters.Length; i++)
        {
            occurring.Clear();
            AddTypeParameters(arguments[i], occurring);
            foreach (var from in occurring)
            {
                var isExpansive = !(arguments[i] is ITypeParameterSymbol argumentParameter &&
                                    GetCanonicalTypeParameter(argumentParameter).IsEqualTo(from));
                edges.Add(new TypeParameterEdge(from, parameters[i], isExpansive, callee, target, throughArgument,
                    reachedMembers));
            }

            if (arguments[i] is INamedTypeSymbol { TypeKind: TypeKind.Struct } argument &&
                GetUse(parameters[i], compilation) is { Kinds: not TypeParameterUse.None } use &&
                OperationCalls.FindParameterlessConstructor(argument) is { } constructor &&
                ((use.Kinds & TypeParameterUse.Reached) != 0 || !constructor.IsImplicitlyDeclared))
            {
                // A member of the argument runs: its type arguments flow as in a call of any member of it
                pending.Push(new CallSite(constructor, callee, true, use.Members));
            }
        }
    }

    // How the bodies that can use parameter run code of its type argument: new Q(), or a member of an interface
    // reached through Q; directly or by passing Q on unchanged to a type parameter that does
    private static TypeArgumentUse GetUse(ITypeParameterSymbol parameter, Compilation compilation) =>
        s_use.For(compilation).GetOrAdd(GetCanonicalTypeParameter(parameter), p => FindUse(p, compilation));

    private static TypeArgumentUse FindUse(ITypeParameterSymbol parameter, Compilation compilation)
    {
        var kinds = TypeParameterUse.None;
        var members = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var seen = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default) { parameter };
        var pending = new Stack<ITypeParameterSymbol>();
        pending.Push(parameter);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var method in GetScope(current, compilation))
            {
                foreach (var (used, use, member) in GetUsedTypeParameters(method, compilation))
                {
                    if (!used.IsEqualTo(current))
                    {
                        continue;
                    }

                    kinds |= use;
                    if (member is not null)
                    {
                        members.Add(member);
                    }
                }

                AddPassedOn(current, method, compilation, seen, pending);
            }
        }

        return new TypeArgumentUse(kinds, members.ToImmutableArray());
    }

    // The type parameters that method passes current on to unchanged (C<current>), not seen before
    private static void AddPassedOn(ITypeParameterSymbol current, IMethodSymbol method, Compilation compilation,
        HashSet<ITypeParameterSymbol> seen, Stack<ITypeParameterSymbol> pending)
    {
        foreach (var callee in DirectCallees.GetWrittenCallees(method, compilation))
        {
            var arguments = GetTypeArguments(callee);
            var parameters = GetTypeParameters(GetCanonicalDefinition(callee));
            for (var i = 0; i < arguments.Length && i < parameters.Length; i++)
            {
                if (arguments[i] is ITypeParameterSymbol argument &&
                    GetCanonicalTypeParameter(argument).IsEqualTo(current) &&
                    seen.Add(parameters[i]))
                {
                    pending.Push(parameters[i]);
                }
            }
        }
    }

    // The type parameters that method's bodies create with new Q() or reach a member of an interface through, with the
    // definition of the member when it is an ordinary method
    private static ImmutableArray<(ITypeParameterSymbol Parameter, TypeParameterUse Use, IMethodSymbol? Member)>
        GetUsedTypeParameters(IMethodSymbol method, Compilation compilation) =>
        s_used.For(compilation).GetOrAdd(GetCanonicalDefinition(method), m =>
        {
            var used = ImmutableArray
                .CreateBuilder<(ITypeParameterSymbol Parameter, TypeParameterUse Use, IMethodSymbol? Member)>();
            if (!DeviceFunctionBodies.TryGet(m, compilation, out var bodies))
            {
                return used.ToImmutable();
            }

            foreach (var body in bodies)
            {
                if (compilation.ContainsSyntaxTree(body.SyntaxTree) &&
                    compilation.GetCachedSemanticModel(body.SyntaxTree).GetOperation(body) is { } operation)
                {
                    AddUses(operation, compilation, used);
                }
            }

            return used.ToImmutable();
        });

    // new Q(), a member of an interface reached through Q, and the Dispose of a using of a Q, in operation and the
    // operations inside it
    private static void AddUses(IOperation operation, Compilation compilation,
        ImmutableArray<(ITypeParameterSymbol Parameter, TypeParameterUse Use, IMethodSymbol? Member)>.Builder used)
    {
        foreach (var node in operation.DescendantsAndSelf())
        {
            if (node is ITypeParameterObjectCreationOperation { Type: ITypeParameterSymbol created })
            {
                used.Add((GetCanonicalTypeParameter(created), TypeParameterUse.Created, null));
            }
            else if (DirectCallees.GetConstrainedReceiver(node) is { } receiver)
            {
                // An accessor, an operator or a conversion is written with the definition of its struct: no node of its own
                used.Add((GetCanonicalTypeParameter(receiver), TypeParameterUse.Reached,
                    (node as IInvocationOperation)?.TargetMethod.OriginalDefinition));
            }
            else if (GetDisposed(node) is { } disposed)
            {
                used.Add((GetCanonicalTypeParameter(disposed), TypeParameterUse.Reached, GetDispose(compilation)));
            }
        }
    }

    private static IMethodSymbol? GetDispose(Compilation compilation)
    {
        foreach (var member in compilation.GetSpecialType(SpecialType.System_IDisposable).GetMembers())
        {
            if (member is IMethodSymbol dispose)
            {
                return dispose;
            }
        }

        return null;
    }

    // The type parameter whose Dispose a using of a value of it runs
    private static ITypeParameterSymbol? GetDisposed(IOperation operation) => operation switch
    {
        IUsingOperation { Locals: [{ Type: ITypeParameterSymbol local }, ..] } => local,
        IUsingOperation { Resources.Type: ITypeParameterSymbol resource } => resource,
        IVariableDeclaratorOperation
        {
            Parent.Parent.Parent: IUsingDeclarationOperation, Symbol.Type: ITypeParameterSymbol declared
        } => declared,
        _ => null
    };

    // A type parameter of a struct, as all bodies that the definition of the struct writes use it (Method is null), or as
    // the body of one ordinary method without a device attribute uses it (Dispose, CompareTo, Add, ...). [WHY] The device
    // runs such a method only where a construct of C# calls it, so it is a node of its own: what it calls belongs to a
    // cycle only when the cycle goes through a call of it, and a method that only host code runs closes none
    private readonly struct Node(IMethodSymbol? method, ITypeParameterSymbol parameter) : IEquatable<Node>
    {
        public IMethodSymbol? Method { get; } = method;

        public ITypeParameterSymbol Parameter { get; } = parameter;

        public bool Equals(Node other) =>
            SymbolEqualityComparer.Default.Equals(Method, other.Method) && Parameter.IsEqualTo(other.Parameter);

        public override bool Equals(object? obj) => obj is Node other && Equals(other);

        public override int GetHashCode() =>
            ((Method is null ? 0 : SymbolEqualityComparer.Default.GetHashCode(Method)) * 397) ^
            SymbolEqualityComparer.Default.GetHashCode(Parameter);
    }

    // The node of parameter in the body of method
    private static Node GetNode(IMethodSymbol method, ITypeParameterSymbol parameter)
    {
        var canonical = GetCanonicalTypeParameter(parameter);
        return new Node(canonical.DeclaringMethod is null && IsUnmarkedStructMethod(method)
            ? GetCanonicalDefinition(method)
            : null, canonical);
    }

    private static bool IsUnmarkedStructMethod(IMethodSymbol method) =>
        method is { MethodKind: MethodKind.Ordinary, ContainingType.TypeKind: TypeKind.Struct } &&
        !method.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
        !method.HasAttribute(KnownAttributes.GpuKernel);

    // The nodes that the edges of node lead to
    private static IEnumerable<Node> GetSuccessors(Node node, Compilation compilation)
    {
        var methods = node.Method is { } own ? ImmutableArray.Create(own) : GetScope(node.Parameter, compilation);
        foreach (var method in methods)
        {
            foreach (var edge in GetEdges(method, compilation))
            {
                if (!edge.From.IsEqualTo(node.Parameter))
                {
                    continue;
                }

                foreach (var target in GetTargets(edge, compilation))
                {
                    yield return target;
                }
            }
        }
    }

    // The nodes that edge leads to. A call of an unmarked method names its struct as well, whose definition writes the
    // other bodies; a callee that reaches its type argument through an interface (the Dispose of a using of a T) runs
    // the methods of it that implement what the callee calls
    private static ImmutableArray<Node> GetTargets(TypeParameterEdge edge, Compilation compilation)
    {
        var target = GetNode(edge.Target, edge.To);
        if (target.Method is null && edge.ReachedMembers.IsEmpty)
        {
            return ImmutableArray.Create(target);
        }

        var targets = ImmutableArray.CreateBuilder<Node>();
        targets.Add(target);
        targets.Add(new Node(null, target.Parameter));
        var type = edge.Target.ContainingType.OriginalDefinition;
        foreach (var reached in edge.ReachedMembers)
        {
            AddImplementations(type, reached, edge.To, targets);
        }

        return targets.ToImmutable();
    }

    // The nodes of the unmarked methods of type that implement member, for each construction of its interface that type
    // implements. When type implements it with no method of its own (the body of the interface member runs, which can call
    // any other member), every unmarked method counts
    private static void AddImplementations(INamedTypeSymbol type, IMethodSymbol member, ITypeParameterSymbol parameter,
        ImmutableArray<Node>.Builder targets)
    {
        var isImplemented = false;
        foreach (var implemented in type.AllInterfaces)
        {
            if (!SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, member.ContainingType))
            {
                continue;
            }

            foreach (var candidate in implemented.GetMembers(member.Name))
            {
                if (SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, member) &&
                    type.FindImplementationForInterfaceMember(candidate) is IMethodSymbol
                    {
                        ContainingType.TypeKind: TypeKind.Struct
                    } implementation)
                {
                    isImplemented = true;
                    if (IsUnmarkedStructMethod(implementation))
                    {
                        targets.Add(GetNode(implementation, parameter));
                    }
                }
            }
        }

        if (isImplemented)
        {
            return;
        }

        foreach (var own in type.GetMembers())
        {
            if (own is IMethodSymbol method && IsUnmarkedStructMethod(method))
            {
                targets.Add(GetNode(method, parameter));
            }
        }
    }

    // The methods whose bodies can use parameter: its method, or every method of its type and of the types in it
    private static ImmutableArray<IMethodSymbol> GetScope(ITypeParameterSymbol parameter, Compilation compilation)
    {
        var canonical = GetCanonicalTypeParameter(parameter);
        return canonical.DeclaringMethod is { } method
            ? ImmutableArray.Create(GetCanonicalDefinition(method))
            : canonical.DeclaringType is { } type
                ? GetMethods(type, compilation)
                : ImmutableArray<IMethodSymbol>.Empty;
    }

    /// <summary>
    /// The methods of <paramref name="type"/> and of the types in it, without the ordinary methods of a struct that only
    /// host code runs.
    /// </summary>
    internal static ImmutableArray<IMethodSymbol> GetMethods(INamedTypeSymbol type, Compilation compilation) =>
        s_methods.For(compilation).GetOrAdd(type.OriginalDefinition, static t =>
        {
            var methods = ImmutableArray.CreateBuilder<IMethodSymbol>();
            AddMethods(t, methods);
            return methods.ToImmutable();
        });

    private static void AddMethods(INamedTypeSymbol type, ImmutableArray<IMethodSymbol>.Builder methods)
    {
        foreach (var member in type.GetMembers())
        {
            switch (member)
            {
                // [WHY] An ordinary method of a struct that no device attribute marks is host code: the device never
                // runs it, so the creations in it add no edge to the graph (the constructors, accessors, conversions and
                // operators are the bodies that the struct definition emits)
                case IMethodSymbol hostMethod when IsUnmarkedStructMethod(hostMethod):
                    break;
                case IMethodSymbol method:
                    methods.Add(GetCanonicalDefinition(method));
                    break;
                case INamedTypeSymbol nested:
                    AddMethods(nested, methods);
                    break;
            }
        }
    }

    // The type parameters that occur in type, at any depth
    private static void AddTypeParameters(ITypeSymbol type, HashSet<ITypeParameterSymbol> parameters)
    {
        switch (type)
        {
            case ITypeParameterSymbol parameter:
                parameters.Add(GetCanonicalTypeParameter(parameter));
                break;
            case INamedTypeSymbol named:
                for (var current = named; current != null; current = current.ContainingType)
                {
                    foreach (var argument in current.TypeArguments)
                    {
                        AddTypeParameters(argument, parameters);
                    }
                }

                break;
            case IArrayTypeSymbol array:
                AddTypeParameters(array.ElementType, parameters);
                break;
            case IPointerTypeSymbol pointer:
                AddTypeParameters(pointer.PointedAtType, parameters);
                break;
        }
    }

    // The type parameters of the method and of each type that contains it, innermost first
    private static ITypeParameterSymbol[] GetTypeParameters(IMethodSymbol definition) =>
        GetWithContainingTypes(definition, definition.TypeParameters, static type => type.TypeParameters);

    // The type arguments of the method and of each type that contains it, in the order of GetTypeParameters
    private static ITypeSymbol[] GetTypeArguments(IMethodSymbol function) =>
        GetWithContainingTypes(function, function.TypeArguments, static type => type.TypeArguments);

    // The items of the method followed by those of each type that contains it, innermost first; the array is as long
    // as the sum of the parts, which a first walk adds up
    private static T[] GetWithContainingTypes<T>(IMethodSymbol method, ImmutableArray<T> own,
        Func<INamedTypeSymbol, ImmutableArray<T>> ofType)
    {
        var count = own.Length;
        for (var type = method.ContainingType; type != null; type = type.ContainingType)
        {
            count += ofType(type).Length;
        }

        var items = new T[count];
        own.CopyTo(items);
        var next = own.Length;
        for (var type = method.ContainingType; type != null; type = type.ContainingType)
        {
            var part = ofType(type);
            part.CopyTo(items, next);
            next += part.Length;
        }

        return items;
    }

    // The strongly connected components of the type-parameter graph of one compilation, found with Tarjan's algorithm
    // from each type parameter the first time it is asked about; a component, once found, never changes
    private sealed class Components(Compilation compilation)
    {
        private readonly object _gate = new();
        private readonly Dictionary<Node, int> _component = new();
        private readonly Dictionary<Node, int> _index = new();
        private readonly Dictionary<Node, int> _lowLink = new();
        private readonly HashSet<Node> _onStack = new();
        private readonly Stack<Node> _stack = new();
        private int _nextIndex;
        private int _nextComponent;

        // Whether from and to are in one component: whether to reaches from again
        public bool AreOnCycle(Node from, Node to)
        {
            lock (_gate)
            {
                try
                {
                    return GetComponent(from) ==
                           GetComponent(to);
                }
                catch (Exception)
                {
                    // [WHY] A search stopped half way leaves nodes on the stack without a component; later questions
                    // would read that state as finished, so it is dropped and the next question starts afresh
                    Reset();
                    throw;
                }
            }
        }

        private void Reset()
        {
            _component.Clear();
            _index.Clear();
            _lowLink.Clear();
            _onStack.Clear();
            _stack.Clear();
            _nextIndex = 0;
            _nextComponent = 0;
        }

        private int GetComponent(Node parameter)
        {
            if (!_component.ContainsKey(parameter))
            {
                Visit(parameter);
            }

            return _component[parameter];
        }

        // Tarjan's algorithm from root, with an explicit stack of the successors still to visit
        private void Visit(Node root)
        {
            var work = new Stack<(Node Node, IEnumerator<Node> Successors)>();
            Open(root, work);
            while (work.Count > 0)
            {
                var (node, successors) = work.Peek();
                if (successors.MoveNext())
                {
                    var next = successors.Current;
                    if (!_index.ContainsKey(next))
                    {
                        Open(next, work);
                    }
                    else if (_onStack.Contains(next))
                    {
                        _lowLink[node] = Math.Min(_lowLink[node], _index[next]);
                    }

                    continue;
                }

                work.Pop();
                if (work.Count > 0)
                {
                    var parent = work.Peek().Node;
                    _lowLink[parent] = Math.Min(_lowLink[parent], _lowLink[node]);
                }

                if (_lowLink[node] == _index[node])
                {
                    Close(node);
                }
            }
        }

        private void Open(Node node,
            Stack<(Node Node, IEnumerator<Node> Successors)> work)
        {
            _index[node] = _nextIndex;
            _lowLink[node] = _nextIndex;
            _nextIndex++;
            _stack.Push(node);
            _onStack.Add(node);
            work.Push((node, GetSuccessors(node, compilation).GetEnumerator()));
        }

        // Pops the component whose root is node
        private void Close(Node node)
        {
            Node member;
            do
            {
                member = _stack.Pop();
                _onStack.Remove(member);
                _component[member] = _nextComponent;
            }
            while (!member.Equals(node));

            _nextComponent++;
        }
    }
}
