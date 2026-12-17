using Kassyi.GSharp.Compiler.Analysis.Checks;
using Microsoft.CodeAnalysis.Operations;
using Names = Kassyi.GSharp.Compiler.GSharpInternalNames.IntegerSemantics;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The Prelude functions (<c>CheckedArithmetic.hpp</c>) that give the C# result of integer arithmetic and conversions in
/// a checked context (#2265): <see cref="OverflowException"/> where the result does not fit the type. <see
/// cref="IntegerSemantics"/> decides where an operation needs one (its facts say whether it is checked); this class
/// names them.
/// </summary>
internal static class CheckedIntegerSemantics
{
    /// <summary>
    /// The function of a checked <c>+</c>, <c>-</c> or <c>*</c> of <paramref name="type"/> (int, uint, long or ulong; a
    /// native-sized integer is taken as long or ulong); null for any other operator or type.
    /// </summary>
    public static string? GetArithmeticHelper(BinaryOperatorKind kind, SpecialType type) =>
        (kind, IntegerSemantics.Canonical(type)) switch
        {
            (BinaryOperatorKind.Add, SpecialType.System_Int32) => Names.AddCheckedInt32,
            (BinaryOperatorKind.Add, SpecialType.System_Int64) => Names.AddCheckedInt64,
            (BinaryOperatorKind.Add, SpecialType.System_UInt32) => Names.AddCheckedUInt32,
            (BinaryOperatorKind.Add, SpecialType.System_UInt64) => Names.AddCheckedUInt64,
            (BinaryOperatorKind.Subtract, SpecialType.System_Int32) => Names.SubtractCheckedInt32,
            (BinaryOperatorKind.Subtract, SpecialType.System_Int64) => Names.SubtractCheckedInt64,
            (BinaryOperatorKind.Subtract, SpecialType.System_UInt32) => Names.SubtractCheckedUInt32,
            (BinaryOperatorKind.Subtract, SpecialType.System_UInt64) => Names.SubtractCheckedUInt64,
            (BinaryOperatorKind.Multiply, SpecialType.System_Int32) => Names.MultiplyCheckedInt32,
            (BinaryOperatorKind.Multiply, SpecialType.System_Int64) => Names.MultiplyCheckedInt64,
            (BinaryOperatorKind.Multiply, SpecialType.System_UInt32) => Names.MultiplyCheckedUInt32,
            (BinaryOperatorKind.Multiply, SpecialType.System_UInt64) => Names.MultiplyCheckedUInt64,
            _ => null
        };

    /// <summary>The function of a checked unary minus of an int or a long; null for any other width.</summary>
    public static string? GetNegationHelper(int width) => width switch
    {
        32 => Names.NegateCheckedInt32,
        64 => Names.NegateCheckedInt64,
        _ => null
    };

    /// <summary>
    /// The function of a signed division or remainder of <paramref name="type"/> that tests the overflow of
    /// <c>MinValue / -1</c>: <paramref name="check"/> says whether it also tests the divisor
    /// (<see cref="DivisionCheck.DivisorAndOverflow"/>) or only the overflow (<see cref="DivisionCheck.Overflow"/>);
    /// null for any other check.
    /// </summary>
    public static string? GetDivisionHelper(bool isDivision, SpecialType type, DivisionCheck check)
    {
        var is32 = IntegerSemantics.Canonical(type) == SpecialType.System_Int32;
        return (check, isDivision, is32) switch
        {
            (DivisionCheck.DivisorAndOverflow, true, true) => Names.DivideCheckedInt32,
            (DivisionCheck.DivisorAndOverflow, true, false) => Names.DivideCheckedInt64,
            (DivisionCheck.DivisorAndOverflow, false, true) => Names.RemainderCheckedInt32,
            (DivisionCheck.DivisorAndOverflow, false, false) => Names.RemainderCheckedInt64,
            (DivisionCheck.Overflow, true, true) => Names.DivideOverflowInt32,
            (DivisionCheck.Overflow, true, false) => Names.DivideOverflowInt64,
            (DivisionCheck.Overflow, false, true) => Names.RemainderOverflowInt32,
            (DivisionCheck.Overflow, false, false) => Names.RemainderOverflowInt64,
            _ => null
        };
    }

    /// <summary>The places that the Prelude function <paramref name="helper"/> takes as its last arguments.</summary>
    public static CheckSites GetErrorSites(string helper) => helper switch
    {
        Names.DivideInt32 or Names.DivideInt64 or Names.DivideUInt32 or Names.DivideUInt64 or
            Names.RemainderInt32 or Names.RemainderInt64 or Names.RemainderUInt32 or Names.RemainderUInt64 =>
            CheckSites.DivideByZero,
        Names.DivideCheckedInt32 or Names.DivideCheckedInt64 or Names.RemainderCheckedInt32 or
            Names.RemainderCheckedInt64 => CheckSites.DivideByZero | CheckSites.Overflow,
        Names.AddCheckedInt32 or Names.AddCheckedInt64 or Names.AddCheckedUInt32 or Names.AddCheckedUInt64 or
            Names.SubtractCheckedInt32 or Names.SubtractCheckedInt64 or Names.SubtractCheckedUInt32 or
            Names.SubtractCheckedUInt64 or Names.MultiplyCheckedInt32 or Names.MultiplyCheckedInt64 or
            Names.MultiplyCheckedUInt32 or Names.MultiplyCheckedUInt64 or Names.NegateCheckedInt32 or
            Names.NegateCheckedInt64 or Names.DivideOverflowInt32 or Names.DivideOverflowInt64 or
            Names.RemainderOverflowInt32 or Names.RemainderOverflowInt64 or Names.NarrowChecked or
            Names.ConvertToCheckedSByte or Names.ConvertToCheckedByte or Names.ConvertToCheckedInt16 or
            Names.ConvertToCheckedUInt16 or Names.ConvertToCheckedInt32 or Names.ConvertToCheckedUInt32 or
            Names.ConvertToCheckedInt64 or Names.ConvertToCheckedUInt64 => CheckSites.Overflow,
        _ => CheckSites.None
    };

    /// <summary>
    /// How an explicit conversion from <paramref name="source"/> to <paramref name="target"/> is written in a checked
    /// context: a function that tests the value, or null when the conversion cannot throw (a widening, a conversion
    /// to a type that holds every value of <paramref name="operandRange"/>, a conversion of a floating-point value to
    /// another, and any conversion that is not between numbers or enums).
    /// </summary>
    /// <param name="source">The type of the operand, with a nullable unwrapped.</param>
    /// <param name="target">The type converted to, with a nullable unwrapped.</param>
    /// <param name="operandRange">The values of an integer operand, or null where they are not known.</param>
    public static CheckedConversion? GetConversion(ITypeSymbol? source, ITypeSymbol? target,
        IntegerRange? operandRange)
    {
        if (UnderlyingOrSelf(source) is not { } from || UnderlyingOrSelf(target) is not { } to)
        {
            return null;
        }

        var needsCast = !SymbolEqualityComparer.Default.Equals(to, target) || to.SpecialType == SpecialType.System_Char;
        if (from.SpecialType is SpecialType.System_Single or SpecialType.System_Double)
        {
            return GetFloatHelper(to.SpecialType) is { } helper
                ? new CheckedConversion(helper, to, from, IsFloat: true, needsCast)
                : null;
        }

        if (IntegerRange.OfType(IntegerSemantics.Canonical(from.SpecialType)) is not { } sourceRange ||
            IntegerRange.OfType(IntegerSemantics.Canonical(to.SpecialType)) is not { } targetRange)
        {
            return null;
        }

        // The operand cannot leave the range of the target: the C cast keeps its value
        var known = operandRange is { } range && sourceRange.Min <= range.Min && range.Max <= sourceRange.Max
            ? range
            : sourceRange;
        return targetRange.Min <= known.Min && known.Max <= targetRange.Max
            ? null
            : new CheckedConversion(Names.NarrowChecked, to, from, IsFloat: false, needsCast);
    }

    private static string? GetFloatHelper(SpecialType target) => IntegerSemantics.Canonical(target) switch
    {
        SpecialType.System_SByte => Names.ConvertToCheckedSByte,
        SpecialType.System_Byte => Names.ConvertToCheckedByte,
        SpecialType.System_Int16 => Names.ConvertToCheckedInt16,
        SpecialType.System_UInt16 or SpecialType.System_Char => Names.ConvertToCheckedUInt16,
        SpecialType.System_Int32 => Names.ConvertToCheckedInt32,
        SpecialType.System_UInt32 => Names.ConvertToCheckedUInt32,
        SpecialType.System_Int64 => Names.ConvertToCheckedInt64,
        SpecialType.System_UInt64 => Names.ConvertToCheckedUInt64,
        _ => null
    };

    private static ITypeSymbol? UnderlyingOrSelf(ITypeSymbol? type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } ? underlying : type;
}
