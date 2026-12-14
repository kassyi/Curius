using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis.Checks;

/// <summary>
/// The <see cref="IntegerRange"/> of an operand bound by Roslyn: the fact of the syntax path, which the check rules
/// (<see cref="DivisionCheckRule"/>) and the overflow analysis of <see cref="IntegerSemantics"/> read.
/// </summary>
internal static class OperationRanges
{
    /// <summary>
    /// The values <paramref name="operand"/> can take: its constant, the range of what an integer conversion converts
    /// (when it fits the target type, the conversion keeps the value), the <c>Length</c> of an array or a span (never
    /// negative), a launch index or dimension of Curius (<see cref="OfLaunchIntrinsic"/>), or the range of its type (an
    /// enum by its underlying type); null for an operand that is not an integer.
    /// </summary>
    /// <remarks>
    /// An int or long operand of an operation of its own type spans the type, which never proves anything; the narrower
    /// types and an int or uint in a long operation (<c>(long)i * i</c>) do.
    /// </remarks>
    public static IntegerRange? Of(IOperation operand)
    {
        if (operand.ConstantValue is { HasValue: true, Value: { } value } &&
            IntegerSemantics.TryGetInteger(value, out var constant))
        {
            return IntegerRange.Constant(constant);
        }

        if (OfType(operand.Type) is not { } range)
        {
            return null;
        }

        if (operand is IConversionOperation { OperatorMethod: null } conversion &&
            Of(conversion.Operand) is { } inner && inner.Min >= range.Min && inner.Max <= range.Max)
        {
            return inner;
        }

        if (IsLength(operand))
        {
            return new IntegerRange(0, range.Max);
        }

        if (OfLaunchIntrinsic(operand) is { } launch)
        {
            return launch;
        }

        return range;
    }

    /// <summary>
    /// The values of <paramref name="property"/> when it is a launch index or dimension of Curius (<c>ThreadIndex.X</c>
    /// and the others of <see cref="OfLaunchIntrinsic(IOperation)"/>); null for any other property.
    /// </summary>
    public static IntegerRange? OfLaunchIntrinsic(IPropertySymbol property)
    {
        if (!property.IsStatic ||
            property.Type.SpecialType != SpecialType.System_Int32 ||
            property.Name is not ("X" or "Y" or "Z") ||
            property.ContainingType is not { } type ||
            !type.ContainingNamespace.IsCoreNamespace())
        {
            return null;
        }

        return type.Name switch
        {
            "ThreadIndex" => new IntegerRange(0, MaxThreadsPerBlock - 1),
            "BlockDimension" => new IntegerRange(1, MaxThreadsPerBlock),
            "BlockIndex" => new IntegerRange(0, int.MaxValue),
            "GridDimension" => new IntegerRange(1, int.MaxValue),
            _ => null
        };
    }

    /// <summary>
    /// Whether <paramref name="property"/> is the <c>Length</c> of an array (<c>System.Array</c>) or of
    /// <c>Span&lt;T&gt;</c> / <c>ReadOnlySpan&lt;T&gt;</c>, which is never negative.
    /// </summary>
    public static bool IsLength(IPropertySymbol property) =>
        !property.IsStatic &&
        property.Name == "Length" &&
        property.Type.SpecialType == SpecialType.System_Int32 &&
        (property.ContainingType.SpecialType == SpecialType.System_Array ||
         (property.ContainingType is { Name: "Span" or "ReadOnlySpan", IsGenericType: true } span &&
          span.ContainingNamespace.IsSystemNamespace()));

    /// <summary>
    /// The range of every value of <paramref name="type"/> (an enum by its underlying type); null for a type that is
    /// not an integer.
    /// </summary>
    public static IntegerRange? OfType(ITypeSymbol? type) =>
        IntegerRange.OfType(UnderlyingOrSelf(type)?.SpecialType ?? SpecialType.None);

    /// <summary>
    /// The values of <c>ThreadIndex</c>, <c>BlockIndex</c>, <c>BlockDimension</c> and <c>GridDimension</c> of Curius: a
    /// block holds at most 1024 threads on every path (the launch limits that the CPU paths enforce as the GPU does),
    /// so a thread index is 0 to 1023 and a block dimension 1 to 1024; a block index is not negative and a grid
    /// dimension is at least 1. Null for any other operand.
    /// </summary>
    public static IntegerRange? OfLaunchIntrinsic(IOperation operand) =>
        operand is IPropertyReferenceOperation { Property: var p } ? OfLaunchIntrinsic(p) : null;

    // The most threads a block holds on every GPU Curius targets, and on the CPU paths
    private const int MaxThreadsPerBlock = 1024;

    // a.Length of an array (System.Array) or of Span<T> / ReadOnlySpan<T>
    private static bool IsLength(IOperation operand) =>
        operand is IPropertyReferenceOperation { Property: var p } && IsLength(p);

    private static ITypeSymbol? UnderlyingOrSelf(ITypeSymbol? type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } ? underlying : type;
}
