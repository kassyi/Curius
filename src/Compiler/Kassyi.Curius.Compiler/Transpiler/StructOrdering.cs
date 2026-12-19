namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Collects the user structs that device code uses and orders them so that each struct is defined after the structs
/// it depends on.
/// </summary>
internal static class StructOrdering
{
    /// <summary>
    /// Recursively registers referenced struct symbols and their field types to ensure necessary forward definitions
    /// are emitted.
    /// </summary>
    public static void RegisterUsedStructIfApplicable(ITypeSymbol? typeSymbol, ref TranspileContext context) =>
        RegisterUsedStructIfApplicable(
            typeSymbol,
            context.Emitter.CurrentStructType,
            context.Query.SemanticModel.Compilation,
            context.Query.UsedStructs,
            context.Reporter);

    /// <inheritdoc cref="RegisterUsedStructIfApplicable(ITypeSymbol?, ref TranspileContext)"/>
    /// <param name="typeSymbol">The type to register.</param>
    /// <param name="currentStructType">The struct whose type parameters the type may name.</param>
    /// <param name="compilation">The compilation.</param>
    /// <param name="usedStructs">The structs registered so far.</param>
    /// <param name="reporter">Receives the failure of a body that makes a larger construction of a struct each time it runs.</param>
    public static void RegisterUsedStructIfApplicable(
        ITypeSymbol? typeSymbol,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs,
        Reporter reporter)
    {
        typeSymbol = StructTypeSubstitution.SubstituteTypeParameters(typeSymbol, currentStructType, compilation);
        // A struct with a function pointer in a type argument has no name to define it by; the use that wrote it fails
        // (CURI0003)
        if (!TryGetUserStruct(typeSymbol, out var namedStruct) || !GlobalCppNames.HasTypeName(namedStruct))
        {
            return;
        }

        // [WHY] A struct written for the definition of a generic struct that creates a larger construction of a struct
        // in use (the `new Deep<Wrap<T>>` of the constructor of Deep<T>) is not registered either: the walk of the
        // bodies has reported it, and each definition would name one more
        if (currentStructType is { IsGenericType: true } writing &&
            IsUnboundedExpansion(writing, namedStruct, compilation, usedStructs))
        {
            return;
        }

        // Another construction of a struct whose members name larger ones without end: the first one has reported it
        if (GrowingGenericStructs.IsLargerConstruction(namedStruct, usedStructs))
        {
            return;
        }

        // The members of the struct name a larger construction of it, and that one the next: reported at the member and
        // not followed. A struct that holds itself by value is the C# compiler's error (CS0523)
        if (StructTypeExpansion.FindMember(namedStruct.OriginalDefinition) is { } endlessMember &&
            !GrowingGenericStructs.HoldsItselfByValue(namedStruct.OriginalDefinition))
        {
            if (usedStructs.Add(namedStruct))
            {
                ReportEndlessMember(endlessMember, namedStruct, reporter);
            }

            return;
        }

        if (ConstructionLimit.IsReached(namedStruct, usedStructs))
        {
            if (usedStructs.Add(namedStruct))
            {
                reporter.Fail(
                    CuriusDiagnostics.GenericInstantiationDoesNotTerminate,
                    namedStruct.OriginalDefinition.Locations[0],
                    (currentStructType ?? namedStruct).OriginalDefinition,
                    namedStruct.OriginalDefinition);
            }

            return;
        }

        if (!usedStructs.Add(namedStruct))
        {
            return;
        }

        foreach (var typeArgument in namedStruct.TypeArguments)
        {
            // A type argument that no member uses may name a larger construction without an end
            if (TryGetUserStruct(typeArgument, out var argumentStruct) &&
                GrowingGenericStructs.IsLargerThroughTypeArguments(argumentStruct, usedStructs))
            {
                continue;
            }

            RegisterUsedStructIfApplicable(typeArgument, currentStructType, compilation, usedStructs, reporter);
        }

        foreach (var member in StructAbiMembers.Get(namedStruct))
        {
            RegisterUsedStructIfApplicable(member.Type, currentStructType, compilation, usedStructs, reporter);
        }

        RegisterConversionTypes(namedStruct, currentStructType, compilation, usedStructs, reporter);

        // A struct that only a constructor or accessor body of this struct names (#1158)
        foreach (var (bodyType, origin) in StructBodyDependencies.Get(namedStruct, compilation))
        {
            if (!ReportsUnboundedExpansion(namedStruct, bodyType, origin, currentStructType, compilation, usedStructs,
                    reporter))
            {
                RegisterUsedStructIfApplicable(bodyType, currentStructType, compilation, usedStructs, reporter);
            }
        }

        // A struct that only a truth operator tested in a body of this struct names: the operator's definition is
        // written after every struct definition (StructTruthOperatorEmitter.WriteTestedDefinitions)
        foreach (var (bodyType, origin) in StructBodyDependencies.GetTestedTruthOperatorTypes(namedStruct, compilation))
        {
            if (!IsTestedExpansion(namedStruct, bodyType, currentStructType, compilation, usedStructs) &&
                !ReportsLimit(namedStruct, bodyType, origin, currentStructType, compilation, usedStructs, reporter))
            {
                RegisterUsedStructIfApplicable(bodyType, currentStructType, compilation, usedStructs, reporter);
            }
        }
    }

    // An indexer parameter has no location of its own in the metadata of its owner: its syntax is the place to point at
    private static void ReportEndlessMember(ISymbol member, INamedTypeSymbol construction, Reporter reporter)
    {
        reporter.Fail(
            CuriusDiagnostics.GenericInstantiationDoesNotTerminate,
            member is IParameterSymbol
                ? member.DeclaringSyntaxReferences[0].GetSyntax().GetLocation()
                : member.Locations[0],
            member.ContainingType.OriginalDefinition,
            construction.OriginalDefinition);
    }

    // Whether created is a larger construction of a struct in use (a construction that grows out of it) that a body of
    // owner makes at every turn of a cycle of type parameters. GenericExpansion shares one node between all members of a
    // type, so an operator false that no condition tests can close its cycle; the bodies that are written decide
    private static bool IsUnboundedExpansion(INamedTypeSymbol owner, INamedTypeSymbol created, Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs) =>
        GrowsOutOfUsed(created, usedStructs) &&
        GenericExpansion.IsExpandingCreation(owner, created, compilation,
            method => StructBodyDependencies.IsEmittedBody(method, compilation)) &&
        StructTruthOperatorEmitter.ReachesExpansiveCycleFromBodies(owner, compilation);

    private static bool GrowsOutOfUsed(INamedTypeSymbol created, HashSet<INamedTypeSymbol> usedStructs) =>
        created.IsGenericType &&
        usedStructs
            .AsStackEnumerable()
            .Any(created, static (used, later) => GrowingGenericStructs.GrowsOutOf(later, used));

    // [WHY] The same for a struct that only a truth operator tested in a body of owner names. The cycle then goes
    // through the operator (the getter of Member<U> tests Owner<U>, whose operator true creates Member<Wrap<U>>), so no
    // member of owner has the expansive edge itself, and the bodies that the members reach are searched. Nothing is
    // reported here: the definitions of those bodies are written, and the condition among them that tests the larger
    // construction reports CURI0126 (StructTruthOperatorEmitter.FindGrownFrom)
    private static bool IsTestedExpansion(
        INamedTypeSymbol owner,
        ITypeSymbol bodyType,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs)
    {
        var substituted = StructTypeSubstitution.SubstituteTypeParameters(bodyType, currentStructType, compilation);
        return TryGetUserStruct(substituted, out var created) &&
               GrowsOutOfUsed(created, usedStructs) &&
               StructTruthOperatorEmitter.ReachesExpansiveCycleFromBodies(owner, compilation);
    }

    // [WHY] A body that creates a larger construction of a definition in use, at every turn of a cycle of its type
    // parameters (Deep<T> creating Deep<Wrap<T>>), would register one more construction for ever, and Curius emits each
    // construction as a C++ type of its own. The creation is reported and not followed (ECMA-335 II.9.2 calls such a
    // set of instantiations infinite)
    private static bool ReportsUnboundedExpansion(
        INamedTypeSymbol owner,
        ITypeSymbol bodyType,
        Location origin,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs,
        Reporter reporter)
    {
        var substituted = StructTypeSubstitution.SubstituteTypeParameters(bodyType, currentStructType, compilation);
        if (!TryGetUserStruct(substituted, out var created) ||
            !IsUnboundedExpansion(owner, created, compilation, usedStructs))
        {
            return ReportsLimit(owner, bodyType, origin, currentStructType, compilation, usedStructs, reporter);
        }

        reporter.Fail(
            CuriusDiagnostics.GenericInstantiationDoesNotTerminate,
            origin,
            owner.OriginalDefinition,
            created.OriginalDefinition);
        return true;
    }

    // [WHY] The expansions that the cycle checks do not see still end: the body that names a construction past the limit
    // is reported, and the construction is kept in usedStructs, which stops the other branches of the expansion
    private static bool ReportsLimit(
        INamedTypeSymbol owner,
        ITypeSymbol bodyType,
        Location origin,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs,
        Reporter reporter)
    {
        var substituted = StructTypeSubstitution.SubstituteTypeParameters(bodyType, currentStructType, compilation);
        if (!TryGetUserStruct(substituted, out var created) || !ConstructionLimit.IsReached(created, usedStructs))
        {
            return false;
        }

        usedStructs.Add(created);
        reporter.Fail(
            CuriusDiagnostics.GenericInstantiationDoesNotTerminate,
            origin,
            owner.OriginalDefinition,
            created.OriginalDefinition);
        return true;
    }

    // The other type of a conversion that is emitted from its body (a ref struct's included) is named there
    private static void RegisterConversionTypes(
        INamedTypeSymbol namedStruct,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs,
        Reporter reporter)
    {
        foreach (var member in namedStruct.GetMembers())
        {
            if (member is not IMethodSymbol conversion ||
                !(StructConversionEmitter.IsEmittedStructConversion(conversion, compilation) ||
                  StructConversionEmitter.HasRefStructConversionBody(conversion, compilation)))
            {
                continue;
            }

            RegisterUsedStructIfApplicable(conversion.ReturnType, currentStructType, compilation, usedStructs, reporter);
            foreach (var parameter in conversion.Parameters)
            {
                RegisterUsedStructIfApplicable(parameter.Type, currentStructType, compilation, usedStructs, reporter);
            }
        }
    }

    /// <summary>
    /// Topologically sorts referenced structs in the current context so that dependent nested structs are declared
    /// first in C++.
    /// </summary>
    public static ImmutableArray<INamedTypeSymbol> GetTopologicallySortedStructs(ref TranspileContext context)
        => GetTopologicallySortedStructs(context.Query.UsedStructs, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Topologically sorts referenced structs so that dependent nested structs are declared first in C++: the
    /// structs of the fields, type arguments and conversions, and the structs that the emitted bodies name
    /// (<see cref="StructBodyDependencies"/>), whose constructors those bodies call. It is the structs of
    /// <see cref="GetEmissionGroups(IEnumerable{INamedTypeSymbol}, Compilation)"/> in order.
    /// </summary>
    public static ImmutableArray<INamedTypeSymbol> GetTopologicallySortedStructs(
        IEnumerable<INamedTypeSymbol> usedStructs, Compilation compilation)
    {
        var sorted = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        foreach (var group in GetEmissionGroups(usedStructs, compilation))
        {
            sorted.AddRange(group.Structs);
        }

        return sorted.ToImmutable();
    }

    /// <summary>The emission groups of the structs registered in the current context.</summary>
    public static ImmutableArray<StructEmissionGroup> GetEmissionGroups(ref TranspileContext context)
        => GetEmissionGroups(context.Query.UsedStructs, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Groups the registered structs for emission, dependencies first. A struct that no other struct depends on
    /// through a cycle is a group of its own, emitted whole as before. Structs that depend on each other through a cycle
    /// (a getter of one creating the other and the reverse) are one group that
    /// <see cref="StructEmissionGroup.DefersBodies"/>: C++ needs each type declared before a body names it and each body
    /// after every definition, so the group is written as forward declarations, definitions with the bodies only
    /// declared, then the bodies.
    /// </summary>
    /// <remarks>
    /// The groups are the strongly connected components of the graph of all dependencies (fields, type arguments,
    /// conversions, emitted bodies), found without recursion (Tarjan), in the order of the old depth-first sort for
    /// structs outside a cycle. Inside a group the structs follow the edges that need the complete type (fields and
    /// type arguments), which C# keeps free of cycles.
    /// </remarks>
    public static ImmutableArray<StructEmissionGroup> GetEmissionGroups(
        IEnumerable<INamedTypeSymbol> usedStructs, Compilation compilation)
    {
        // [WHY] CUDA C++ requires full struct definitions in dependency order before value-type usage as fields.
        var structSet = new HashSet<INamedTypeSymbol>(usedStructs, SymbolEqualityComparer.Default);
        ConstructionLimit.RemoveReached(structSet);
        var tarjan = new ComponentSearch(structSet, compilation);
        foreach (var s in structSet)
        {
            tarjan.Visit(s);
        }

        return tarjan.Groups.ToImmutable();
    }

    // The registered structs that s depends on, in the order the old sort visited them. fullTypeOnly keeps the edges
    // that need the complete type of the other struct (fields and type arguments)
    private static ImmutableArray<INamedTypeSymbol> GetDependencies(INamedTypeSymbol s,
        ISet<INamedTypeSymbol> structSet, Compilation compilation, bool fullTypeOnly)
    {
        // A struct that depends on no other is common, so the builder is made when the first dependency is found
        ImmutableArray<INamedTypeSymbol>.Builder? dependencies = null;
        foreach (var typeArgument in s.TypeArguments)
        {
            AddDependency(typeArgument, s, structSet, ref dependencies);
        }

        foreach (var member in StructAbiMembers.Get(s))
        {
            AddDependency(member.Type, s, structSet, ref dependencies);
        }

        if (fullTypeOnly)
        {
            return dependencies?.ToImmutable() ?? [];
        }

        // The other type of a conversion comes first: the conversion functions after the struct use its value, and
        // a ref struct also names it in the conversion members it declares
        foreach (var member in s.GetMembers())
        {
            if (member is not IMethodSymbol
                {
                    MethodKind: MethodKind.Conversion, IsImplicitlyDeclared: false
                } conversion)
            {
                continue;
            }

            AddDependency(conversion.ReturnType, s, structSet, ref dependencies);
            foreach (var parameter in conversion.Parameters)
            {
                AddDependency(parameter.Type, s, structSet, ref dependencies);
            }
        }

        // [WHY] A body that creates another struct calls its constructor function, which C++ needs declared first
        foreach (var (bodyType, _) in StructBodyDependencies.Get(s, compilation))
        {
            AddDependency(bodyType, s, structSet, ref dependencies);
        }

        return dependencies?.ToImmutable() ?? [];
    }

    // [WHY] The owner itself is skipped: it depends on itself in no useful way
    private static void AddDependency(ITypeSymbol type, INamedTypeSymbol owner, ISet<INamedTypeSymbol> structSet,
        ref ImmutableArray<INamedTypeSymbol>.Builder? dependencies)
    {
        if (TryGetUserStruct(type, out var dep) && !dep.IsEqualTo(owner) && structSet.Contains(dep))
        {
            dependencies ??= ImmutableArray.CreateBuilder<INamedTypeSymbol>();
            dependencies.Add(dep);
        }
    }

    // Tarjan's strongly connected components with an explicit stack, so that the depth of the struct graph does not
    // matter. A component is complete after every component it depends on, which is the emission order
    private sealed class ComponentSearch(ISet<INamedTypeSymbol> structSet, Compilation compilation)
    {
        private readonly Dictionary<INamedTypeSymbol, int> _index = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<INamedTypeSymbol, int> _lowLink = new(SymbolEqualityComparer.Default);
        private readonly HashSet<INamedTypeSymbol> _onStack = new(SymbolEqualityComparer.Default);
        private readonly Stack<INamedTypeSymbol> _stack = new();

        public ImmutableArray<StructEmissionGroup>.Builder Groups { get; } =
            ImmutableArray.CreateBuilder<StructEmissionGroup>();

        public void Visit(INamedTypeSymbol root)
        {
            if (_index.ContainsKey(root))
            {
                return;
            }

            var work = new Stack<(INamedTypeSymbol Struct, ImmutableArray<INamedTypeSymbol> Edges, int Next)>();
            Enter(root, work);
            while (work.Count > 0)
            {
                var (current, edges, next) = work.Pop();
                if (next < edges.Length)
                {
                    work.Push((current, edges, next + 1));
                    var dependency = edges[next];
                    if (!_index.ContainsKey(dependency))
                    {
                        Enter(dependency, work);
                    }
                    else if (_onStack.Contains(dependency))
                    {
                        _lowLink[current] = Math.Min(_lowLink[current], _index[dependency]);
                    }

                    continue;
                }

                if (_lowLink[current] == _index[current])
                {
                    Groups.Add(CompleteComponent(current));
                }

                if (work.Count > 0)
                {
                    var parent = work.Peek().Struct;
                    _lowLink[parent] = Math.Min(_lowLink[parent], _lowLink[current]);
                }
            }
        }

        private void Enter(INamedTypeSymbol s,
            Stack<(INamedTypeSymbol Struct, ImmutableArray<INamedTypeSymbol> Edges, int Next)> work)
        {
            _index[s] = _index.Count;
            _lowLink[s] = _index[s];
            _stack.Push(s);
            _onStack.Add(s);
            work.Push((s, GetDependencies(s, structSet, compilation, fullTypeOnly: false), 0));
        }

        private StructEmissionGroup CompleteComponent(INamedTypeSymbol head)
        {
            // Most components are one struct: the first one off the stack is the head, and no list is made for it
            var first = _stack.Pop();
            _onStack.Remove(first);
            if (first.IsEqualTo(head))
            {
                return new StructEmissionGroup([head], DefersBodies: false);
            }

            var members = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
            members.Add(first);
            INamedTypeSymbol member;
            do
            {
                member = _stack.Pop();
                _onStack.Remove(member);
                members.Add(member);
            }
            while (!member.IsEqualTo(head));

            return new StructEmissionGroup(OrderByCompleteTypes(members.ToImmutable()), DefersBodies: true);
        }

        // The structs of a cycle ordered by the edges that need a complete type (depth-first post-order)
        private ImmutableArray<INamedTypeSymbol> OrderByCompleteTypes(ImmutableArray<INamedTypeSymbol> members)
        {
            var group = new HashSet<INamedTypeSymbol>(members, SymbolEqualityComparer.Default);
            var ordered = ImmutableArray.CreateBuilder<INamedTypeSymbol>(members.Length);
            var done = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            // Members come off the Tarjan stack last-entered first; the order of entry is the old visit order, so they
            // are read from the last
            for (var i = members.Length - 1; i >= 0; i--)
            {
                var start = members[i];
                if (done.Contains(start))
                {
                    continue;
                }

                var work = new Stack<(INamedTypeSymbol Struct, ImmutableArray<INamedTypeSymbol> Edges, int Next)>();
                done.Add(start);
                work.Push((start, GetDependencies(start, group, compilation, fullTypeOnly: true), 0));
                while (work.Count > 0)
                {
                    var (current, edges, next) = work.Pop();
                    if (next < edges.Length)
                    {
                        work.Push((current, edges, next + 1));
                        if (done.Add(edges[next]))
                        {
                            work.Push((edges[next], GetDependencies(edges[next], group, compilation, fullTypeOnly: true), 0));
                        }

                        continue;
                    }

                    ordered.Add(current);
                }
            }

            return ordered.MoveToImmutable();
        }
    }

    private static bool TryGetUserStruct(ITypeSymbol? typeSymbol, [NotNullWhen(true)] out INamedTypeSymbol? namedStruct)
    {
        // [WHY] Array-like wrappers (T[], Memory<T>, ImmutableArray<T>, ...) reach the device as CuriusArray<T>; only
        // their element type can be a user struct.
        // [WHY] A StackLinq enumerable (StackEnumerable<...>, SelectEnumerator<...>) is a template of StackLinq.cuh on
        // the device, which the `auto` local of an unfused query holds; a definition from its C# fields (a Func as a
        // delegate field) would only fail its layout checks (#1086).
        // [WHY] A Nullable<S> is the template System_Nullable<S> of the prelude, which needs S defined first; Nullable
        // itself is not a user type, so S is what is registered and ordered (#1888), also as the element of an
        // array-like type (S?[], Span<S?>, Memory<S?>)
        // [WHY] A SharedMemory<S> reaches the device as S*, which C++ needs S declared before (a field of one, #2163)
        var unwrapped = typeSymbol is INamedTypeSymbol { TypeArguments: [var shared] } &&
                        typeSymbol.IsSharedMemoryType()
            ? shared
            : typeSymbol?.UnwrapNullable();
        var structType = unwrapped.TryGetArrayLikeElementType(out var elementType)
            ? elementType.UnwrapNullable()
            : unwrapped;
        if (structType is INamedTypeSymbol candidate && EmittedUserTypes.IsEmittedUserType(candidate) &&
            !StackLinqHelper.IsStackLinqType(candidate))
        {
            namedStruct = candidate;
            return true;
        }

        namedStruct = null;
        return false;
    }
}
