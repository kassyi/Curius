namespace Kassyi.Curius.Compiler.Layout;

/// <summary>
/// A generic struct whose members name larger and larger constructions of itself, without end
/// (<see cref="StructTypeExpansion"/>): by value (<c>G&lt;T&gt; { G&lt;G&lt;T&gt;&gt; Inner; }</c> and
/// <c>A&lt;T&gt; { B&lt;A&lt;A&lt;T&gt;&gt;&gt; Inner; }</c>, C# error CS0523) or through arrays
/// (<c>N&lt;T&gt; { N&lt;T[]&gt;[] Kids; }</c>, valid C#). A walk over its members meets <c>G&lt;int&gt;</c>,
/// <c>G&lt;G&lt;int&gt;&gt;</c>, ... and never the same constructed type twice, so a set of the structs already met
/// does not stop it on its own; a walk stops at the second construction of such a definition. The constructions of any
/// other definition are finitely many, and the walk searches each of them.
/// </summary>
internal static class GrowingGenericStructs
{
    /// <summary>
    /// For a walk with a set of the structs it has met that follows arrays, properties or type arguments: whether
    /// <paramref name="type"/> is a construction that grows out of one in <paramref name="met"/> (each type argument
    /// holds the earlier one's, as <c>G&lt;int[,]&gt;</c> holds <c>int</c>) of a definition whose members name a
    /// construction of itself. Another construction (<c>G&lt;M&gt;</c> after <c>G&lt;int&gt;</c>) is searched once
    /// like any struct, and so is <c>Pair&lt;Pair&lt;int&gt;&gt;</c>, whose definition names only its type argument.
    /// </summary>
    /// <remarks>
    /// Known limit: what only the larger construction holds (<c>G&lt;T&gt; { G&lt;T[,]&gt;[] K; T Leaf; }</c>, where
    /// the <c>Leaf</c> of <c>G&lt;int[,]&gt;</c> is a multidimensional array) is not searched. A definition that stops a
    /// walk is reported as CURI0126 where its member names the larger construction (<c>StructOrdering</c>), so what the
    /// stopped walk leaves out is never run. A walk that follows type arguments to a type that no member of its struct
    /// uses (<c>Tag&lt;V&lt;V&lt;T&gt;&gt;&gt;</c>) asks <see cref="IsLargerThroughTypeArguments{T}"/> instead.
    /// </remarks>
    public static bool IsLargerConstruction<T>(ITypeSymbol type, HashSet<T> met)
        where T : class, ITypeSymbol =>
        type is INamedTypeSymbol { IsGenericType: true, TypeKind: TypeKind.Struct } named &&
        met
            .AsStackEnumerable()
            .Any(named, static (other, entered) => other is INamedTypeSymbol earlier && IsAnotherConstruction(entered, earlier)) &&
        StructTypeExpansion.IsEndless(named.OriginalDefinition);

    /// <summary>
    /// The same as <see cref="IsLargerConstruction{T}"/> for a walk that follows every type argument of a struct, also
    /// one that no member of the struct uses, and the type arguments of delegates and classes: the definition counts as
    /// endless also when only such an argument grows (<see cref="StructTypeExpansion.IsEndlessThroughTypeArguments"/>).
    /// </summary>
    public static bool IsLargerThroughTypeArguments<T>(ITypeSymbol type, HashSet<T> met)
        where T : class, ITypeSymbol =>
        type is INamedTypeSymbol { IsGenericType: true, TypeKind: TypeKind.Struct } named &&
        met
            .AsStackEnumerable()
            .Any(named, static (other, entered) => other is INamedTypeSymbol earlier && IsAnotherConstruction(entered, earlier)) &&
        StructTypeExpansion.IsEndlessThroughTypeArguments(named.OriginalDefinition);

    private static bool IsAnotherConstruction(INamedTypeSymbol later, INamedTypeSymbol earlier) =>
        SymbolEqualityComparer.Default.Equals(later.OriginalDefinition, earlier.OriginalDefinition) &&
        !SymbolEqualityComparer.Default.Equals(later, earlier);

    /// <summary>
    /// The same question as <see cref="IsLargerConstruction{T}"/> for one struct that is open: whether
    /// <paramref name="later"/> is another construction of the definition of <paramref name="earlier"/>, whose members
    /// name larger constructions of it without end.
    /// </summary>
    internal static bool IsLargerConstructionOf(INamedTypeSymbol later, INamedTypeSymbol earlier) =>
        later is { IsGenericType: true, TypeKind: TypeKind.Struct } &&
        IsAnotherConstruction(later, earlier) &&
        StructTypeExpansion.IsEndless(later.OriginalDefinition);

    /// <summary>
    /// For a walk that keeps the depth of each struct it has open: whether <paramref name="type"/> is a larger
    /// construction of one of them (as <see cref="IsLargerConstruction{T}"/>), and the depth of the shallowest one.
    /// </summary>
    internal static bool TryFindGrownFrom(INamedTypeSymbol type, Dictionary<ITypeSymbol, int> open, out int depth)
    {
        depth = int.MaxValue;
        if (type is not { IsGenericType: true, TypeKind: TypeKind.Struct } || open.Count == 0)
        {
            return false;
        }

        var found = false;
        foreach (var entry in open)
        {
            if (entry.Value < depth && entry.Key is INamedTypeSymbol earlier && IsAnotherConstruction(type, earlier))
            {
                depth = entry.Value;
                found = true;
            }
        }

        if (found && !StructTypeExpansion.IsEndless(type.OriginalDefinition))
        {
            depth = int.MaxValue;
            return false;
        }

        return found;
    }

    /// <summary>
    /// For a layout walk, which follows fields by value: whether <paramref name="structType"/> is a construction of a
    /// definition that holds a construction of itself by value (the CS0523 rule), and <paramref name="path"/> holds
    /// another construction of it. <c>V&lt;V&lt;int&gt;&gt;</c> of
    /// <c>V&lt;T&gt; { T X; V&lt;T&gt; Swapped =&gt; default; }</c> is laid out in full.
    /// </summary>
    public static bool HoldsAnotherConstructionByValue(INamedTypeSymbol structType, HashSet<INamedTypeSymbol> path) =>
        structType.IsGenericType &&
        path
            .AsStackEnumerable()
            .Any(structType, static (other, entered) =>
                !SymbolEqualityComparer.Default.Equals(other, entered) &&
                SymbolEqualityComparer.Default.Equals(other.OriginalDefinition, entered.OriginalDefinition)) &&
        HoldsItselfByValue(structType.OriginalDefinition);

    /// <summary>
    /// Whether <paramref name="later"/> is another construction of the definition of <paramref name="earlier"/> whose
    /// every type argument holds the earlier one's (<c>G&lt;int[,]&gt;</c> holds <c>int</c>).
    /// </summary>
    internal static bool GrowsOutOf(INamedTypeSymbol later, INamedTypeSymbol earlier)
    {
        if (SymbolEqualityComparer.Default.Equals(later, earlier) ||
            !SymbolEqualityComparer.Default.Equals(later.OriginalDefinition, earlier.OriginalDefinition))
        {
            return false;
        }

        for (var i = 0; i < later.TypeArguments.Length; i++)
        {
            if (!Holds(later.TypeArguments[i], earlier.TypeArguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    // Whether part is whole, or an element or type argument of it at any depth
    private static bool Holds(ITypeSymbol whole, ITypeSymbol part) =>
        SymbolEqualityComparer.Default.Equals(whole, part) ||
        whole switch
        {
            IArrayTypeSymbol array => Holds(array.ElementType, part),
            IPointerTypeSymbol pointer => Holds(pointer.PointedAtType, part),
            INamedTypeSymbol named => named.TypeArguments
                .AsStackEnumerable()
                .Any(part, static (argument, p) => Holds(argument, p)),
            _ => false
        };

    /// <summary>
    /// The CS0523 rule on constructed field types: whether a field of <paramref name="definition"/>, or of a struct
    /// held by value below it (as constructed there: <c>B&lt;A&lt;A&lt;T&gt;&gt;&gt;.V</c> is
    /// <c>A&lt;A&lt;T&gt;&gt;</c>, a Nullable's value included), is a construction of <paramref name="definition"/>.
    /// </summary>
    public static bool HoldsItselfByValue(INamedTypeSymbol definition)
    {
        var searched = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default) { definition };
        var pending = new Queue<INamedTypeSymbol>();
        pending.Enqueue(definition);
        while (pending.Count > 0)
        {
            foreach (var member in pending.Dequeue().GetMembers())
            {
                if (member is not IFieldSymbol { IsStatic: false } field ||
                    field.Type.UnwrapNullable() is not INamedTypeSymbol { TypeKind: TypeKind.Struct } held)
                {
                    continue;
                }

                if (SymbolEqualityComparer.Default.Equals(held.OriginalDefinition, definition))
                {
                    return true;
                }

                QueueOnce(held, searched, pending);
            }
        }

        return false;
    }

    // Queues a construction not searched yet. [WHY] One that grows out of a searched construction of its definition
    // (B<B<int>> after B<int> of B<U> { B<B<U>> Inner; }) is not queued: it would make the search endless, and what it
    // holds by value is what the smaller one holds, with larger type arguments
    private static void QueueOnce(INamedTypeSymbol held, HashSet<INamedTypeSymbol> searched,
        Queue<INamedTypeSymbol> pending)
    {
        if (!searched.Contains(held) &&
            !searched
                .AsStackEnumerable()
                .Any(held, static (earlier, later) => GrowsOutOf(later, earlier)) &&
            searched.Add(held))
        {
            pending.Enqueue(held);
        }
    }
}
