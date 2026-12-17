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
/// this limit ends all of them, on one condition: no definition of a construction past the limit is ever written
/// (<see cref="IsPast"/>), because its body would name the next one. It is far above what a program writes or an
/// expression of generic structs builds.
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

    /// <summary>The truth operators of grown constructions of one struct that one walk follows.</summary>
    private const int MaxGrownOperators = 256;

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
    /// Whether a walk that follows the truth operators <paramref name="met"/> ends at <paramref name="truthOperator"/>:
    /// its struct is past the limit, or the walk follows too many operators of grown constructions of that struct.
    /// </summary>
    /// <param name="truthOperator">The operator that a condition tests.</param>
    /// <param name="met">The operators that the walk follows already.</param>
    /// <param name="isInStruct">
    /// Whether the body of a struct member holds the condition. The conditions that a kernel itself writes are as many
    /// as its source has, so they are not counted.
    /// </param>
    public static bool IsReached(IMethodSymbol truthOperator, IEnumerable<IMethodSymbol> met, bool isInStruct)
    {
        var type = truthOperator.ContainingType;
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
            if (SymbolEqualityComparer.Default.Equals(earlier, truthOperator))
            {
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(earlier.OriginalDefinition, truthOperator.OriginalDefinition) &&
                Exceeds(earlier.ContainingType, GrownNesting))
            {
                grown++;
            }
        }

        return grown >= MaxGrownOperators;
    }

    /// <summary>
    /// Whether <paramref name="type"/> itself is past the limit: its use is reported, and its definition is not
    /// written.
    /// </summary>
    public static bool IsPast(INamedTypeSymbol type) => Exceeds(type, MaxNesting);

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
