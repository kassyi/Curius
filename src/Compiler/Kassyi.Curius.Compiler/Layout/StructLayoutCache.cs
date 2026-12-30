namespace Kassyi.Curius.Compiler.Layout;

/// <summary>
/// The layout of each struct, computed once per dialect and kept as long as the struct's symbol: a layout asks for the
/// layout of every struct it holds, and the validation and the transfer class ask again, so without the table the work
/// grows with the number of paths into a struct (twice per level of nesting), not with the number of structs.
/// </summary>
/// <remarks>
/// The symbols of a compilation go away with it, so a result never outlives the code it was computed from, as with the
/// name tables of <c>GlobalCppNames</c>. Only a result that the walk reached without meeting a struct already on its
/// path is kept (<see cref="StructPath.CutCount"/>): a struct that holds itself (CS0523) has a layout that depends on
/// where the walk started, and must come out as it did without the table.
/// </remarks>
internal static class StructLayoutCache
{
    private static readonly ConditionalWeakTable<INamedTypeSymbol, DialectEntries<StructLayoutInfo>> s_layouts = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, DialectEntries<CachedStructPlan>> s_plans = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, StrongBox<HostLayout>> s_hostLayouts = new();
    private static readonly ConditionalWeakTable<IAssemblySymbol, ConstructionTables> s_constructions = new();

    /// <summary>The layout kept for <paramref name="structType"/> under <paramref name="dialect"/>, if any.</summary>
    public static bool TryGet(INamedTypeSymbol structType, ITranspilerDialect dialect, out StructLayoutInfo layout)
    {
        layout = default;
        if (s_layouts.TryGetValue(structType, out var entries) && entries.TryGet(dialect.Name, out layout))
        {
            return true;
        }

        if (!TryGetConstructions(structType, out var constructions))
        {
            return false;
        }

        var layouts = constructions.Layouts;
        DialectEntries<StructLayoutInfo>? byValue;
        lock (layouts)
        {
            if (!layouts.TryGetValue(structType, out byValue))
            {
                return false;
            }
        }

        return byValue.TryGet(dialect.Name, out layout);
    }

    /// <summary>Keeps <paramref name="layout"/>; a second result for the same struct and dialect is equal.</summary>
    public static void Add(INamedTypeSymbol structType, ITranspilerDialect dialect, StructLayoutInfo layout)
    {
        s_layouts.GetValue(structType, static _ => new DialectEntries<StructLayoutInfo>()).Set(dialect.Name, layout);
        if (TryGetConstructions(structType, out var constructions))
        {
            var layouts = constructions.Layouts;
            DialectEntries<StructLayoutInfo>? byValue;
            lock (layouts)
            {
                if (!layouts.TryGetValue(structType, out byValue))
                {
                    byValue = new DialectEntries<StructLayoutInfo>();
                    layouts.Add(structType, byValue);
                }
            }

            byValue.Set(dialect.Name, layout);
        }
    }

    // [WHY] Roslyn builds a new symbol for every use of a construction, so the same construction reached by two members
    // (G<Node> in A and in B) is two symbols and the table above misses on the second. Held by a chain of constructions
    // each twice, that is the exponential growth that the table is there to prevent; a construction is therefore also
    // found by value. The tables belong to the source assembly that the construction is made of, and are collected
    // with it: an assembly of metadata (corlib) is shared by the compilations that an editor replaces one after the
    // other, so a table kept there for ValueTuple<Node, int> would hold every earlier compilation of Node.
    private static bool TryGetConstructions(INamedTypeSymbol structType,
        [NotNullWhen(true)] out ConstructionTables? constructions)
    {
        constructions = null;
        if (ReferenceEquals(structType, structType.OriginalDefinition))
        {
            return false;
        }

        var owner = FindOwner(structType);
        if (owner is null)
        {
            return false;
        }

        constructions = s_constructions.GetValue(owner, static _ => new ConstructionTables());
        return true;
    }

    // The source assembly of the types that make up the construction; null when the types come from more than one
    // source assembly, since a table kept under either would hold symbols of the other past its own life, or from a library
    // that the source assembly does not reference (the tuple (A.S, Lib.S) of a project that references the project A
    // and Lib): A outlives an edit that replaces Lib, and its table would keep the old Lib.S. A construction of
    // metadata only (ValueTuple<Lib.S, int>) goes under the one of its assemblies that references all the others (Lib,
    // which references corlib), and is not kept by value when none does: a table kept under corlib would hold Lib.S
    // after an editor replaced the reference to Lib, since corlib is shared by both compilations
    private static IAssemblySymbol? FindOwner(INamedTypeSymbol structType)
    {
        IAssemblySymbol? owner = null;
        var metadata = ImmutableArray.CreateBuilder<IAssemblySymbol>(4);
        if (!TryCollectAssemblies(structType, ref owner, metadata))
        {
            return null;
        }

        if (owner is null)
        {
            return FindReferencingAssembly(metadata);
        }

        return ReferencesAll(owner, metadata) ? owner : null;
    }

    private static bool ReferencesAll(IAssemblySymbol assembly, ImmutableArray<IAssemblySymbol>.Builder others)
    {
        for (var i = 0; i < others.Count; i++)
        {
            if (!References(assembly, others[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static IAssemblySymbol? FindReferencingAssembly(ImmutableArray<IAssemblySymbol>.Builder assemblies)
    {
        for (var i = 0; i < assemblies.Count; i++)
        {
            var candidate = assemblies[i];
            if (ReferencesAll(candidate, assemblies))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool ContainsAssembly(ImmutableArray<IAssemblySymbol>.Builder assemblies, IAssemblySymbol assembly)
    {
        for (var i = 0; i < assemblies.Count; i++)
        {
            if (SymbolEqualityComparer.Default.Equals(assemblies[i], assembly))
            {
                return true;
            }
        }

        return false;
    }

    private static bool References(IAssemblySymbol assembly, IAssemblySymbol other)
    {
        if (SymbolEqualityComparer.Default.Equals(assembly, other))
        {
            return true;
        }

        foreach (var module in assembly.Modules)
        {
            foreach (var referenced in module.ReferencedAssemblySymbols)
            {
                if (SymbolEqualityComparer.Default.Equals(referenced, other))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryCollectAssemblies(ITypeSymbol type, ref IAssemblySymbol? owner,
        ImmutableArray<IAssemblySymbol>.Builder metadata)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return TryCollectAssemblies(array.ElementType, ref owner, metadata);
            case IPointerTypeSymbol pointer:
                return TryCollectAssemblies(pointer.PointedAtType, ref owner, metadata);
        }

        var definition = type.OriginalDefinition;
        if (definition.ContainingAssembly is { } assembly)
        {
            if (definition.IsDeclaredInSource())
            {
                if (owner is not null && !SymbolEqualityComparer.Default.Equals(owner, assembly))
                {
                    return false;
                }

                owner = assembly;
            }
            else if (!ContainsAssembly(metadata, assembly))
            {
                metadata.Add(assembly);
            }
        }

        if (type is INamedTypeSymbol named)
        {
            // The type arguments of the outer types (Outer<S>.Mid.Inner) are not arguments of the nested type itself
            if (named.ContainingType is { } outer && !TryCollectAssemblies(outer, ref owner, metadata))
            {
                return false;
            }

            foreach (var argument in named.TypeArguments)
            {
                if (!TryCollectAssemblies(argument, ref owner, metadata))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private sealed class ConstructionTables
    {
        public Dictionary<INamedTypeSymbol, DialectEntries<StructLayoutInfo>> Layouts { get; } =
            new(SymbolEqualityComparer.Default);

        public Dictionary<INamedTypeSymbol, HostLayout> Hosts { get; } = new(SymbolEqualityComparer.Default);
    }

    /// <summary>
    /// The transfer plan kept for <paramref name="structType"/> under <paramref name="dialect"/>, if there is one. It
    /// is found by the symbol itself, not by an equal one: a plan is also kept per call of the planner, by value.
    /// </summary>
    public static bool TryGetPlan(INamedTypeSymbol structType, ITranspilerDialect dialect,
        [NotNullWhen(true)] out CachedStructPlan? plan)
    {
        plan = null;
        return s_plans.TryGetValue(structType, out var entries) && entries.TryGet(dialect.Name, out plan);
    }

    /// <summary>Keeps <paramref name="plan"/>; a second plan for the same struct and dialect is equal.</summary>
    public static void AddPlan(INamedTypeSymbol structType, ITranspilerDialect dialect, CachedStructPlan plan) =>
        s_plans.GetValue(structType, static _ => new DialectEntries<CachedStructPlan>()).Set(dialect.Name, plan);

    /// <summary>The host layout kept for <paramref name="structType"/>, if any (it has no dialect).</summary>
    public static bool TryGetHost(INamedTypeSymbol structType, out HostLayout layout)
    {
        if (s_hostLayouts.TryGetValue(structType, out var box))
        {
            layout = box.Value;
            return true;
        }

        if (TryGetConstructions(structType, out var constructions))
        {
            var hosts = constructions.Hosts;
            lock (hosts)
            {
                return hosts.TryGetValue(structType, out layout);
            }
        }

        layout = default;
        return false;
    }

    /// <summary>Keeps the host layout of <paramref name="structType"/>.</summary>
    public static void AddHost(INamedTypeSymbol structType, HostLayout layout)
    {
        s_hostLayouts.GetValue(structType, _ => new StrongBox<HostLayout>(layout));
        if (TryGetConstructions(structType, out var constructions))
        {
            var hosts = constructions.Hosts;
            lock (hosts)
            {
                hosts[structType] = layout;
            }
        }
    }

    // The dialects that ask are few (CUDA and C++), so a list under a lock is enough; two threads that compute the same
    // layout at once store the same value
    private sealed class DialectEntries<T>
    {
        private readonly ImmutableArray<(string Dialect, T Value)>.Builder _entries =
            ImmutableArray.CreateBuilder<(string Dialect, T Value)>(2);

        public bool TryGet(string dialect, [MaybeNullWhen(false)] out T value)
        {
            lock (_entries)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    var entry = _entries[i];
                    if (entry.Dialect == dialect)
                    {
                        value = entry.Value;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }

        public void Set(string dialect, T value)
        {
            lock (_entries)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Dialect == dialect)
                    {
                        return;
                    }
                }

                _entries.Add((dialect, value));
            }
        }
    }
}
