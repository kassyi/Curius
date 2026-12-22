using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Remembers which type symbol first wrote a struct definition under each C++ name, so that a second, different symbol
/// with the same name is reported instead of being skipped by the include guard of the first.
/// </summary>
internal static class TypeNameClaims
{
    private static readonly ConditionalWeakTable<Compilation, Dictionary<string, INamedTypeSymbol>> s_claims = new();

    /// <summary>
    /// Returns the type that already holds <paramref name="cppName"/> when it is not <paramref name="type"/>, else
    /// <see langword="null"/> (the name was free or is held by the same type, whatever its tuple elements are called).
    /// </summary>
    public static INamedTypeSymbol? FindOtherClaimant(Compilation compilation, string cppName, INamedTypeSymbol type)
    {
        var claims = s_claims.GetOrCreateValue(compilation);
        lock (claims)
        {
            if (!claims.TryGetValue(cppName, out var first))
            {
                claims.Add(cppName, type);
                return null;
            }

            return IsSameType(first, type) ? null : first;
        }
    }

    // [WHY] IsEqualTo tells G<(int A, int B)> from G<(int C, int D)>, which have one layout and rightly one C++ name
    private static bool IsSameType(ITypeSymbol a, ITypeSymbol b) => (a, b) switch
    {
        (INamedTypeSymbol x, INamedTypeSymbol y) => IsSameNamedType(x, y),
        (IArrayTypeSymbol x, IArrayTypeSymbol y) => x.Rank == y.Rank && IsSameType(x.ElementType, y.ElementType),
        (IPointerTypeSymbol x, IPointerTypeSymbol y) => IsSameType(x.PointedAtType, y.PointedAtType),
        _ => a.IsEqualTo(b)
    };

    private static bool IsSameNamedType(INamedTypeSymbol a, INamedTypeSymbol b)
    {
        a = a.IsTupleType ? a.TupleUnderlyingType ?? a : a;
        b = b.IsTupleType ? b.TupleUnderlyingType ?? b : b;
        if (!a.OriginalDefinition.IsEqualTo(b.OriginalDefinition) || a.TypeArguments.Length != b.TypeArguments.Length)
        {
            return false;
        }

        for (var i = 0; i < a.TypeArguments.Length; i++)
        {
            if (!IsSameType(a.TypeArguments[i], b.TypeArguments[i]))
            {
                return false;
            }
        }

        return a.ContainingType is not { } outer || (b.ContainingType is { } other && IsSameNamedType(outer, other));
    }
}
