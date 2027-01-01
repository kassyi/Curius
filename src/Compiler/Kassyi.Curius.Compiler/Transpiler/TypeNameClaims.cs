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

            return first.IsEqualToIgnoringTupleNames(type) ? null : first;
        }
    }
}
