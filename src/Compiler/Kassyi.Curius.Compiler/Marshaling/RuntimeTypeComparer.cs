namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Compares types as the runtime does: the names of tuple elements do not count, so <c>(byte A, int B)[]</c> and
/// <c>(byte X, int Y)[]</c> are one type and two fields of these types may hold one array.
/// </summary>
/// <remarks><see cref="SymbolEqualityComparer.Default"/> tells such tuples apart.</remarks>
internal sealed class RuntimeTypeComparer : IEqualityComparer<ITypeSymbol>
{
    /// <summary>The comparer.</summary>
    public static readonly RuntimeTypeComparer Instance = new();

    private RuntimeTypeComparer()
    {
    }

    /// <inheritdoc/>
    public bool Equals(ITypeSymbol? x, ITypeSymbol? y)
    {
        if (SymbolEqualityComparer.Default.Equals(x, y))
        {
            return true;
        }

        return (x, y) switch
        {
            (IArrayTypeSymbol a, IArrayTypeSymbol b) => a.Rank == b.Rank && Equals(a.ElementType, b.ElementType),
            (IPointerTypeSymbol a, IPointerTypeSymbol b) => Equals(a.PointedAtType, b.PointedAtType),
            (INamedTypeSymbol a, INamedTypeSymbol b) => EqualsNamed(WithoutNames(a), WithoutNames(b)),
            _ => false
        };
    }

    /// <inheritdoc/>
    public int GetHashCode(ITypeSymbol obj) => obj switch
    {
        IArrayTypeSymbol array => (GetHashCode(array.ElementType) * 31) + array.Rank,
        IPointerTypeSymbol pointer => (GetHashCode(pointer.PointedAtType) * 31) + 1,
        INamedTypeSymbol named => SymbolEqualityComparer.Default.GetHashCode(WithoutNames(named).OriginalDefinition),
        _ => SymbolEqualityComparer.Default.GetHashCode(obj)
    };

    // The same definition with the same type arguments, those of the containing types included
    private bool EqualsNamed(INamedTypeSymbol x, INamedTypeSymbol y)
    {
        if (!SymbolEqualityComparer.Default.Equals(x.OriginalDefinition, y.OriginalDefinition) ||
            x.TypeArguments.Length != y.TypeArguments.Length)
        {
            return false;
        }

        for (var i = 0; i < x.TypeArguments.Length; i++)
        {
            if (!Equals(x.TypeArguments[i], y.TypeArguments[i]))
            {
                return false;
            }
        }

        return (x.ContainingType, y.ContainingType) is not ({ } outerX, { } outerY) || Equals(outerX, outerY);
    }

    private static INamedTypeSymbol WithoutNames(INamedTypeSymbol type) =>
        type is { IsTupleType: true, TupleUnderlyingType: { } underlying } ? underlying : type;
}
