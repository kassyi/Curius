namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>Tells which conversions of a tuple change the types of its elements.</summary>
internal static class TupleElementConversion
{
    /// <summary>
    /// Whether the conversion of <paramref name="source"/> to <paramref name="target"/> converts the elements of a
    /// tuple to other element types, also as the value of a <c>Nullable</c> on either side (<c>(int, int)?</c> to
    /// <c>(long, long)?</c>): C++ has no conversion between two <c>System_ValueTuple</c> specializations, so it is
    /// written element by element.
    /// </summary>
    public static bool ConvertsElements(ITypeSymbol source, ITypeSymbol target) =>
        source.UnwrapNullable() is INamedTypeSymbol { IsTupleType: true } sourceTuple &&
        target.UnwrapNullable() is INamedTypeSymbol { IsTupleType: true } targetTuple &&
        !SymbolEqualityComparer.Default.Equals(sourceTuple, targetTuple);
}
