namespace Kassyi.Curius.Compiler.Helpers;

/// <summary>
/// Compares symbols as <see cref="SymbolEqualityComparer.Default"/> does, with a hash code that depends on the order in
/// which generic types are nested. For a table that can hold many constructions of the same few definitions.
/// </summary>
/// <remarks>
/// [WHY] The hash code of a Roslyn type adds up those of its definition and its type arguments, so <c>A&lt;B&lt;int&gt;&gt;</c>
/// and <c>B&lt;A&lt;int&gt;&gt;</c> have the same one. A table of n such types then compares each with most of the others.
/// </remarks>
internal sealed class ConstructedSymbolComparer : IEqualityComparer<ISymbol>
{
    public static readonly ConstructedSymbolComparer Instance = new();

    private ConstructedSymbolComparer()
    {
    }

    public bool Equals(ISymbol? x, ISymbol? y) => SymbolEqualityComparer.Default.Equals(x, y);

    public int GetHashCode(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol type => Combine(type, type.TypeArguments),
        IMethodSymbol method => Combine(method, method.TypeArguments),
        _ => SymbolEqualityComparer.Default.GetHashCode(symbol)
    };

    private int Combine(ISymbol symbol, ImmutableArray<ITypeSymbol> arguments)
    {
        unchecked
        {
            var hash = SymbolEqualityComparer.Default.GetHashCode(symbol.OriginalDefinition);
            if (symbol.ContainingType is { } containing)
            {
                hash = Mix(hash, GetHashCode(containing));
            }

            foreach (var argument in arguments)
            {
                hash = Mix(hash, GetHashCode(argument));
            }

            return hash;
        }
    }

    // An exclusive or before the product: a sum would give A<B<int>> and B<A<int>> the same value
    private static int Mix(int hash, int next) => unchecked((hash ^ (next + (next >> 15))) * 16777619);
}
