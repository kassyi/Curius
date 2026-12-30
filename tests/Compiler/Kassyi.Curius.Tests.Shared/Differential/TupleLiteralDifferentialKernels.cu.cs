#nullable enable
using Kassyi.Curius.Core;

using IntPair = (int A, int B);

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct with an implicit conversion to <c>long</c>, which a deconstruction applies to the element.</summary>
public struct TupleWrapped
{
    public int Value;

    public static implicit operator long(TupleWrapped wrapped) => wrapped.Value * 10L;
}

/// <summary>
/// Tuple literals with <c>Nullable</c> elements, a deconstruction of a tuple value, and the comparison of tuples:
/// <c>==</c> and <c>!=</c> evaluate every element of both sides, left to right, and compare the elements pairwise after
/// converting each pair to its common type.
/// </summary>
public static partial class TupleLiteralDifferentialKernels
{
    public static readonly string[] ComparisonColumns =
    [
        "equal_swapped",
        "not_equal_same_key",
        "mixed_sign_equal",
        "evaluation_order",
        "value_equal",
        "nested_equal",
        "literal_nullable_has",
        "literal_nullable_value",
        "function_result_sum",
        "tuple_alias_sum",
        "null_literal_equal",
        "null_literal_not_equal",
        "variable_mixed_sign_equal",
    ];

    [GpuDeviceFunction]
    public static int Tick(ref int trace, int digit)
    {
        trace = trace * 10 + digit;
        return digit;
    }

    [GpuDeviceFunction]
    public static (int, int) Pair(int x) => (x + 1, x * 2);

    [GpuKernel]
    public static void TupleComparison(NullablePairOperands operands, int[] results)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= operands.FirstPresence.Length)
        {
            return;
        }

        int? a = default;
        if (operands.FirstPresence[tid] != 0)
        {
            a = operands.FirstValues[tid];
        }

        int? b = default;
        if (operands.SecondPresence[tid] != 0)
        {
            b = operands.SecondValues[tid];
        }

        int x = operands.FirstValues[tid];
        int y = operands.SecondValues[tid];

        // Lifted element comparison: two nulls are equal, a null and a value are not
        bool equalSwapped = (a, b) == (b, a);
        bool notEqualSameKey = (a, 1) != (b, 1);

        // int and uint elements are compared as long, so that -1 and 4294967295 differ
        bool mixedSignEqual = (x, -1) == ((uint)y, -1L);

        // The same pair held in variables is not converted by Roslyn: the emitter promotes int and uint itself
        var intPair = (x, 1);
        var uintPair = ((uint)y, 1);
        bool variableMixedSignEqual = intPair == uintPair;

        // A null element of a literal has no type of its own: it takes the type of the element on the other side
        bool nullLiteralEqual = (a, 1) == (null, 1);
        bool nullLiteralNotEqual = (null, 1) != (a, 1);

        // Every element is evaluated even when the first pair already differs
        int trace = 0;
        bool order = (Tick(ref trace, 1), Tick(ref trace, 2)) == (Tick(ref trace, 3), Tick(ref trace, 4));

        // A value of a tuple type is evaluated once
        var left = (a, x);
        var right = (b, x);
        bool valueEqual = left == right;
        bool nestedEqual = ((a, 1), y) == ((a, 1), y);

        // A tuple literal keeps a Nullable element as it is
        var literal = (a, y);
        var (first, second) = literal;

        // A deconstruction takes the elements of a tuple that a device function returns, and of an alias of a tuple type
        var (pairFirst, pairSecond) = Pair(x);
        IntPair aliased = (a ?? 3, y);

        int o = tid * 13;
        results[o + 0] = equalSwapped ? 1 : 0;
        results[o + 1] = notEqualSameKey ? 1 : 0;
        results[o + 2] = mixedSignEqual ? 1 : 0;
        results[o + 3] = order ? 100000 + trace : trace;
        results[o + 4] = valueEqual ? 1 : 0;
        results[o + 5] = nestedEqual ? 1 : 0;
        results[o + 6] = first.HasValue ? 1 : 0;
        results[o + 7] = (first ?? -7) + second;
        results[o + 8] = pairFirst + pairSecond;
        results[o + 9] = aliased.A + aliased.B;
        results[o + 10] = nullLiteralEqual ? 1 : 0;
        results[o + 11] = nullLiteralNotEqual ? 1 : 0;
        results[o + 12] = variableMixedSignEqual ? 1 : 0;
    }

    [GpuDeviceFunction]
    public static (TupleWrapped, int) MakeWrappedPair(int x)
    {
        TupleWrapped wrapped = default;
        wrapped.Value = x;
        return (wrapped, x + 1);
    }

    // Each element of a deconstruction is converted to its variable as C# converts it: through the user-defined operator,
    // numerically, and by the explicit conversion of a tuple cast
    [GpuKernel]
    public static void ElementConversions(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        long wide;
        int count;
        (wide, count) = MakeWrappedPair(x);
        (long typedWide, int typedCount) = MakeWrappedPair(x + 1);

        var pair = (x, 2);
        var (castFirst, castSecond) = ((long, long))pair;
        long assignedFirst;
        long assignedSecond;
        (assignedFirst, assignedSecond) = ((long, long))pair;
        var (narrowFirst, narrowSecond) = ((byte, byte))pair;

        long widened;
        int kept;
        (widened, kept) = pair;

        int col = t * 12;
        dst[col + 0] = (int)wide;
        dst[col + 1] = (int)(wide >> 32);
        dst[col + 2] = count;
        dst[col + 3] = (int)typedWide;
        dst[col + 4] = typedCount;
        dst[col + 5] = (int)castFirst;
        dst[col + 6] = (int)castSecond;
        dst[col + 7] = (int)assignedFirst;
        dst[col + 8] = narrowFirst * 1000 + narrowSecond;
        dst[col + 9] = (int)widened;
        dst[col + 10] = kept;
        dst[col + 11] = (int)(castFirst >> 31);
    }

    public static readonly string[] ConversionFormColumns =
    [
        "nested_literal_first",
        "nested_literal_second",
        "cast_saturated_first",
        "cast_saturated_second",
        "cast_nullable",
        "tuple_leaf_first",
        "tuple_leaf_second",
        "cast_compared",
        "null_pair_equal",
        "nested_null_pair_not_equal",
        "slot",
        "slot_target_first",
        "slot_target_second",
        "slot_count",
    ];
#pragma warning disable CS8619 // The tuple cast that unwraps a Nullable element is a form under test
    // Conversions that C++ cannot make of a whole System_ValueTuple, nor of a Nullable or a double element, are made
    // element by element as C# makes them; a pair of null literals is equal; the target of a deconstruction is found
    // before a user-defined element conversion runs
    [GpuKernel]
    public static void TupleConversionForms(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int col = t * 14;

        // A tuple element of a literal converted to a tuple of other element types
        var pair = (x, x >> 1);
        ((long, long), int) nested = (pair, 3);

        // A tuple cast of double elements saturates, and NaN gives 0, as .NET converts a double to an int
        double v = (x & 3) == 0 ? double.NaN : x * 1e7;
        var doubles = (v, -v);
        var (saturatedFirst, saturatedSecond) = ((int, int))doubles;

        // A tuple cast of a Nullable element reads its value
        int? present = x;
        var withNullable = (present, 4);
        var (unwrapped, four) = ((int, int))withNullable;

        // A tuple element assigned to a variable of another tuple type
        ((int, int), int) outer = ((x, 2), 3);
        (long, long) destination = default;
        int rest = 0;
        (destination, rest) = outer;

        // An explicit tuple cast converts the elements before they are compared
        var halves = (x + 0.5, 0.0);
        bool castCompared = ((int, int))halves == (x, 0);

        // A pair of null literals is equal, also in a nested literal
        int i = x;
        bool nullPairEqual = (null, i) == (null, i);
        bool nestedNullPairNotEqual = ((null, i), 1) != ((null, i + 1), 1);

        // The target dst[col + 11 + dst[col + 10]] is found before the conversion writes dst[col + 10]
        dst[col + 10] = 0;
        dst[col + 11] = 0;
        dst[col + 12] = 0;
        var writerPair = (new TupleSlotWriter { Slots = dst, Slot = col + 10, Value = 5 + (x & 7) }, 2);
        int count = 0;
        (dst[col + 11 + dst[col + 10]], count) = writerPair;

        dst[col + 0] = (int)(nested.Item1.Item1 + nested.Item2);
        dst[col + 1] = (int)nested.Item1.Item2;
        dst[col + 2] = saturatedFirst;
        dst[col + 3] = saturatedSecond;
        dst[col + 4] = unwrapped + four;
        dst[col + 5] = (int)destination.Item1 + rest;
        dst[col + 6] = (int)destination.Item2;
        dst[col + 7] = castCompared ? 1 : 0;
        dst[col + 8] = nullPairEqual ? 1 : 0;
        dst[col + 9] = nestedNullPairNotEqual ? 1 : 0;
        dst[col + 13] = count;
    }
}
#pragma warning restore CS8619
/// <summary>
/// A struct whose implicit conversion to <c>int</c> writes a slot of an array: a deconstruction runs it after it finds
/// the locations of its targets.
/// </summary>
public struct TupleSlotWriter
{
    public int[] Slots;
    public int Slot;
    public int Value;

    public static implicit operator int(TupleSlotWriter writer)
    {
        writer.Slots[writer.Slot] = 1;
        return writer.Value;
    }
}

// The Nullable tuple forms sit after the types above, so that their generated sites keep their lines
public static partial class TupleLiteralDifferentialKernels
{
    public static readonly string[] NullableConversionFormColumns =
    [
        "payload_first",
        "payload_second",
        "payload_absent",
        "explicit_cast",
        "store_first",
        "store_second",
        "store_absent",
        "conditional_first",
        "conditional_second",
        "cast_shape_equal",
    ];
#pragma warning disable CS8619 // The tuple cast that unwraps a Nullable tuple element is a form under test
    // A Nullable tuple element converted to a Nullable tuple of other element types keeps its absence and converts the
    // elements of its value; an explicit cast in a tuple literal converts as the cast does alone; the temporaries of a
    // conditional deconstruction hold the converted values; a cast that unwraps a Nullable tuple element compares the
    // elements of its value
    [GpuKernel]
    public static void NullableTupleConversionForms(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int col = t * 10;

        (int, int)? present = (x, x >> 1);
        (int, int)? absent = null;
        ((long, long)?, int) converted = (present, 3);
        ((long, long)?, int) convertedAbsent = (absent, 4);

        double v = (x & 3) == 0 ? double.NaN : x * 1e7;
        var withCast = ((int)v, 3);

        ((int, int)?, int) source = ((x, 2), 5);
        ((int, int)?, int) sourceAbsent = (null, 6);
        (long, long)? stored = default;
        (long, long)? storedAbsent = (1L, 1L);
        int count = 0;
        (stored, count) = source;
        (storedAbsent, count) = sourceAbsent;

        ((int, int), int) left = ((x, 1), 7);
        ((int, int), int) right = ((x + 1, 2), 8);
        (long, long) chosen = default;
        int chosenCount = 0;
        (chosen, chosenCount) = (x & 1) == 0 ? left : right;

        ((int, int)? Pair, int Tail) withPair = ((x, 2), 3);
        bool castShapeEqual = (((int, int), int))withPair == ((x, 2), 3);

        dst[col + 0] = (int)(converted.Item1.Value.Item1 + converted.Item2);
        dst[col + 1] = (int)converted.Item1.Value.Item2;
        dst[col + 2] = convertedAbsent.Item1.HasValue ? 1 : convertedAbsent.Item2;
        dst[col + 3] = withCast.Item1 + withCast.Item2;
        dst[col + 4] = (int)stored.Value.Item1 + count;
        dst[col + 5] = (int)stored.Value.Item2;
        dst[col + 6] = storedAbsent.HasValue ? 1 : 0;
        dst[col + 7] = (int)chosen.Item1 + chosenCount;
        dst[col + 8] = (int)chosen.Item2;
        dst[col + 9] = castShapeEqual ? 1 : 0;
    }
}
#pragma warning restore CS8619
// The conditional common type forms sit after the forms above, so that their generated sites keep
// their lines
public static partial class TupleLiteralDifferentialKernels
{
    public static readonly string[] CommonTypeFormColumns =
    [
        "conditional_rounded_first",
        "conditional_rounded_second",
        "conditional_declared_first",
        "conditional_count",
    ];

    // A branch of a conditional deconstruction is converted to the type of the conditional before its elements reach
    // their variables, so an int element read through float rounds (16777217 becomes 16777216) before it is widened to
    // double, also for a variable that the deconstruction declares with the conditional's element type
    [GpuKernel]
    public static void ConditionalCommonTypeForms(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int col = t * 4;

        ((int, int), int) wide = ((16777217 + (x & 0), x & 7), 1);
        ((float, float), int) narrow = ((0.5f, 1.5f), 2);
        (double, double) chosen = default;
        int count = 0;
        (chosen, count) = (x & 1) == 0 ? wide : narrow;
        var (declared, declaredCount) = (x & 1) == 0 ? wide : narrow;

        dst[col + 0] = (int)((long)chosen.Item1 - 16777000);
        dst[col + 1] = (int)chosen.Item2;
        dst[col + 2] = (int)((long)declared.Item1 - 16777000);
        dst[col + 3] = count * 10 + declaredCount;
    }
}

public static partial class TupleLiteralDifferentialKernels
{
    public static readonly string[] CastFormColumns =
    [
        "equal_of_cast_tuple",
        "deconstructed_cast_nullable",
        "plain_cast_nullable",
        "cast_to_nullable",
        "cast_of_absent",
        "cast_of_tuple",
        "cast_to_narrower",
        "cast_to_wrapped_nullable",
    ];

    // A cast of a tuple, or of a Nullable one, to other element types converts each element, as an operand of ==, as
    // the value of a deconstruction and on its own
    [GpuKernel]
    public static void TupleCastForms(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t] >> 4;
        (int, int)? p = (1, x);
        (int, int)? none = null;
        var pair = (x, 2);
        (double, int)? real = (x * 1e7, 5);

        // Roslyn itself fails to compile ((long, long))p == ... (an internal error), so the cast of the tuple is compared
        bool equal = ((long, long))pair == (4L, 2L);
        var (first, second) = ((long, long))p;
        var plain = ((long, long))p;
        var lifted = ((long, long)?)p;
        var absent = ((long, long)?)none;
        var tuple = ((long, long))pair;
        var narrowed = ((int, short))real;
        var wrapped = ((long, long)?)pair;

        int col = t * 8;
        dst[col + 0] = equal ? 1 : 0;
        dst[col + 1] = (int)(first * 10 + second);
        dst[col + 2] = (int)(plain.Item1 + plain.Item2 * 3);
        dst[col + 3] = lifted.HasValue ? (int)lifted.Value.Item2 : -1;
        dst[col + 4] = absent.HasValue ? 1 : 0;
        dst[col + 5] = (int)(tuple.Item1 - tuple.Item2);
        dst[col + 6] = narrowed.Item1 + narrowed.Item2;
        dst[col + 7] = wrapped.HasValue ? (int)wrapped.Value.Item1 : -1;
    }
}
