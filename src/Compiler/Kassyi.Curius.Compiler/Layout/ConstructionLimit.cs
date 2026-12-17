namespace Kassyi.Curius.Compiler.Layout;

/// <summary>
/// The size at which a walk over the constructions of generic structs stops following a program that makes a larger
/// construction at every step, whatever the walk knows about why it grows.
/// </summary>
/// <remarks>
/// [WHY] The cycle checks (<see cref="Analysis.GenericExpansion"/>, <see cref="Analysis.ReachedExpansion"/>,
/// <see cref="GrowingGenericStructs"/>) report an endless expansion at its first turn, but they follow calls, and each
/// form they do not model (a field read of <c>default(H&lt;L&lt;T&gt;&gt;)</c>, arguments that trade places as they
/// grow) would overflow the stack or never return. Every endless expansion nests its type arguments without bound, so
/// this limit ends all of them, on two conditions. Once a construction past the limit has been met, no definition of a
/// grown one is written (<see cref="RemoveReached"/>), because its body would name the next ones. And a list that the
/// bodies themselves extend (the truth operators they test, the structs they dispose) counts its entries, because it
/// grows level by level: one that branches has too many entries long before the first is past the limit. Both are far
/// above what a program writes or an expression of generic structs builds.
/// </remarks>
internal static class ConstructionLimit
{
    /// <summary>The type arguments inside each other that a construction may have.</summary>
    private const int MaxNesting = 64;

    /// <summary>
    /// The types that a construction may name in all (<c>Pair&lt;T, T&gt;</c> doubles them at each turn).
    /// </summary>
    private const int MaxParts = 1024;

    /// <summary>The nesting from which a construction counts as one that grew.</summary>
    private const int GrownNesting = 4;

    /// <summary>
    /// The grown constructions of one struct whose truth operator, or whose <c>Dispose</c>, one walk follows.
    /// </summary>
    private const int MaxGrownMembers = 256;

    /// <summary>
    /// Whether a walk that has met <paramref name="met"/> ends at <paramref name="type"/>: the type is past the limit,
    /// or it has grown and the walk has met one past the limit, which the caller adds to <paramref name="met"/>.
    /// </summary>
    /// <remarks>
    /// [WHY] The second case keeps a depth-first walk of an expansion that branches
    /// (<c>G&lt;L&lt;A&gt;, M&lt;A&gt;&gt;</c> and <c>G&lt;M&lt;A&gt;, L&lt;A&gt;&gt;</c>) from trying every
    /// combination once one of them has reached the limit.
    /// </remarks>
    public static bool IsReached(INamedTypeSymbol type, HashSet<INamedTypeSymbol> met) =>
        Exceeds(type, GrownNesting) &&
        (IsPast(type) ||
         met
             .AsStackEnumerable()
             .Any(IsPast));

    /// <summary>
    /// Whether a walk that follows <paramref name="met"/>, truth operators or disposed structs, ends at
    /// <paramref name="next"/>: its struct is past the limit, or the walk follows too many grown constructions of that
    /// struct.
    /// </summary>
    /// <param name="next">The operator that a condition tests, or the struct that a <c>using</c> disposes.</param>
    /// <param name="met">The operators or the structs that the walk follows already.</param>
    /// <param name="isInStruct">
    /// Whether the body of a struct member holds the condition or the <c>using</c>. Those that a kernel itself writes
    /// are as many as its source has, so they are not counted.
    /// </param>
    public static bool IsReached(ISymbol next, IEnumerable<ISymbol> met, bool isInStruct)
    {
        var type = GetStruct(next);
        if (!Exceeds(type, GrownNesting))
        {
            return false;
        }

        if (IsPast(type))
        {
            return true;
        }

        if (!isInStruct)
        {
            return false;
        }

        var grown = 0;
        foreach (var earlier in met)
        {
            if (SymbolEqualityComparer.Default.Equals(earlier, next))
            {
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(earlier.OriginalDefinition, next.OriginalDefinition) &&
                Exceeds(GetStruct(earlier), GrownNesting))
            {
                grown++;
            }
        }

        return grown >= MaxGrownMembers;
    }

    /// <summary>
    /// Removes the structs whose definitions are not written from <paramref name="structs"/>: the grown ones, when one
    /// of the set is past the limit. That one has been reported, so the program fails without them.
    /// </summary>
    /// <remarks>
    /// [WHY] Removing only the ones past the limit is not enough when the expansion branches: the first branch is
    /// reported, and the definitions of the others would name twice as many constructions at every level up to the
    /// limit.
    /// </remarks>
    public static void RemoveReached(HashSet<INamedTypeSymbol> structs)
    {
        if (structs
            .AsStackEnumerable()
            .Any(IsPast))
        {
            structs.RemoveWhere(static type => Exceeds(type, GrownNesting));
        }
    }

    private static INamedTypeSymbol GetStruct(ISymbol symbol) => symbol as INamedTypeSymbol ?? symbol.ContainingType;

    private static bool IsPast(INamedTypeSymbol type) => Exceeds(type, MaxNesting);

    private static bool Exceeds(INamedTypeSymbol type, int nesting)
    {
        var parts = MaxParts;
        return Exceeds(type, nesting, ref parts);
    }

    private static bool Exceeds(ITypeSymbol type, int nesting, ref int parts)
    {
        if (nesting < 0 || --parts < 0)
        {
            return true;
        }

        switch (type)
        {
            case IArrayTypeSymbol array:
                return Exceeds(array.ElementType, nesting - 1, ref parts);
            case IPointerTypeSymbol pointer:
                return Exceeds(pointer.PointedAtType, nesting - 1, ref parts);
            case INamedTypeSymbol named:
                for (var current = named; current != null; current = current.ContainingType)
                {
                    foreach (var argument in current.TypeArguments)
                    {
                        if (Exceeds(argument, nesting - 1, ref parts))
                        {
                            return true;
                        }
                    }
                }

                return false;
            default:
                return false;
        }
    }
}
