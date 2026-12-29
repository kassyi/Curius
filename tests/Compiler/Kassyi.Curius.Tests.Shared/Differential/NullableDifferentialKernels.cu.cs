#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public struct DiffNullablePairHolder
{
    public int? First;
    public int? Second;
    public int Tag;
}

public struct NullableCoalesceOperands
{
    [GpuReadOnly] public int[] FirstPresence;
    [GpuReadOnly] public int[] FirstValues;
    [GpuReadOnly] public int[] SecondPresence;
    [GpuReadOnly] public int[] SecondValues;
    [GpuReadOnly] public int[] Fallbacks;
}

public struct NullablePairOperands
{
    [GpuReadOnly] public int[] FirstPresence;
    [GpuReadOnly] public int[] FirstValues;
    [GpuReadOnly] public int[] SecondPresence;
    [GpuReadOnly] public int[] SecondValues;
}

public struct WiderWithNarrowerNullableOperands
{
    [GpuReadOnly] public int[] WidePresence;
    [GpuReadOnly] public int[] WideValues;
    [GpuReadOnly] public int[] NarrowPresence;
    [GpuReadOnly] public short[] NarrowSignedValues;
    [GpuReadOnly] public ushort[] NarrowUnsignedValues;
}

public struct NarrowCoalescePromotionOperands
{
    [GpuReadOnly] public int[] Conditions;
    [GpuReadOnly] public byte[] ByteValues;
    [GpuReadOnly] public ushort[] UInt16Values;
}

/// <summary>
/// Differential kernels (<c>Nullable&lt;T&gt;</c> / <c>T?</c> representation, <c>HasValue</c>,
/// <c>Value</c>, null-coalescing <c>??</c>, compound <c>??=</c>, type promotion in <c>??</c>, and null comparisons of empty
/// spans and nullable array-like structs).
/// </summary>
public static partial class NullableDifferentialKernels
{
    public static readonly string[] CoalesceAndSideEffectsColumns =
    [
        "coalesced_val",
        "side_counter",
        "chained_val",
        "holder_first_val",
        "holder_second_val",
        "assign_counter",
        "has_flags",
    ];

    public static readonly string[] DeviceFunctionsAndKleeneColumns =
    [
        "lifted_add_has",
        "lifted_add_val",
        "kleene_and_code",
        "kleene_or_code",
    ];

    public static readonly string[] FloatCoalesceWithNaNColumns =
    [
        "coalesced_float",
    ];

    public static readonly string[] CoalesceWiderWithNarrowerColumns =
    [
        "int_coalesce_short_val",
        "int_coalesce_ushort_val",
    ];

    [GpuDeviceFunction]
    public static int? ProduceNullableWithSideEffect(int hasVal, int val, ref int counter)
    {
        counter += 1;
        int? result = default;
        if (hasVal != 0)
        {
            result = val;
        }

        return result;
    }

    [GpuDeviceFunction]
    public static int ProduceFallbackWithSideEffect(int fallback, ref int counter)
    {
        counter += 10;
        return fallback;
    }

    [GpuDeviceFunction]
    public static int? HelperLiftedAdd(int? a, int? b)
    {
        int? res = default;
        if (a.HasValue && b.HasValue)
        {
            res = a.Value + b.Value;
        }

        return res;
    }

    [GpuDeviceFunction]
    public static bool? HelperKleeneAnd(bool? a, bool? b)
    {
        bool? res = default;
        if (a.HasValue && !a.Value)
        {
            res = false;
        }
        else if (b.HasValue && !b.Value)
        {
            res = false;
        }
        else if (a.HasValue && b.HasValue)
        {
            res = true;
        }

        return res;
    }

    [GpuDeviceFunction]
    public static bool? HelperKleeneOr(bool? a, bool? b)
    {
        bool? res = default;
        if (a.HasValue && a.Value)
        {
            res = true;
        }
        else if (b.HasValue && b.Value)
        {
            res = true;
        }
        else if (a.HasValue && b.HasValue)
        {
            res = false;
        }

        return res;
    }

    [GpuKernel]
    public static void NullableCoalesceAndSideEffects(
        NullableCoalesceOperands operands,
        int[] results)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= operands.FirstPresence.Length)
        {
            return;
        }

        var hasA = operands.FirstPresence;
        var valsA = operands.FirstValues;
        var hasB = operands.SecondPresence;
        var valsB = operands.SecondValues;
        var fallbacks = operands.Fallbacks;
        var r = results;

        int f = fallbacks[tid];

        // 1. Null-coalescing `a ?? fallback` with side effects in both `a` and `fallback`:
        //    `a` must be evaluated exactly once; `fallback` must be evaluated only when `!a.HasValue`.
        int sideCounter = 0;
        int coalesced1 = ProduceNullableWithSideEffect(hasA[tid], valsA[tid], ref sideCounter)
                         ?? ProduceFallbackWithSideEffect(f, ref sideCounter);

        // 2. Chained `a ?? b ?? f` where `a` and `b` are `int?`:
        int? a = default;
        if (hasA[tid] != 0)
        {
            a = valsA[tid];
        }

        int? b = default;
        if (hasB[tid] != 0)
        {
            b = valsB[tid];
        }

        int? chainedNullable = a ?? b;
        int chainedVal = (a ?? b) ?? f;

        // 3. `??=` compound assignment on struct fields:
        DiffNullablePairHolder holder = new DiffNullablePairHolder
        {
            First = a,
            Second = b,
            Tag = 5
        };
        int assignCounter = 0;
        holder.First ??= ProduceFallbackWithSideEffect(f + 1, ref assignCounter);
        holder.Second ??= ProduceFallbackWithSideEffect(f + 2, ref assignCounter);

        int hasFlags = (a.HasValue ? 1 : 0)
                       | (b.HasValue ? 2 : 0)
                       | (chainedNullable.HasValue ? 4 : 0)
                       | (holder.First.HasValue ? 8 : 0)
                       | (holder.Second.HasValue ? 16 : 0);

        int o = tid * 7;
        r[o + 0] = coalesced1;
        r[o + 1] = sideCounter;
        r[o + 2] = chainedVal;
        r[o + 3] = holder.First ?? -999;
        r[o + 4] = holder.Second ?? -999;
        r[o + 5] = assignCounter;
        r[o + 6] = hasFlags;
    }

    [GpuKernel]
    public static void NullableDeviceFunctionsAndKleeneLogic(
        NullablePairOperands operands,
        int[] results)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= operands.FirstPresence.Length)
        {
            return;
        }

        var hasA = operands.FirstPresence;
        var valsA = operands.FirstValues;
        var hasB = operands.SecondPresence;
        var valsB = operands.SecondValues;
        var r = results;

        int? a = default;
        if (hasA[tid] != 0)
        {
            a = valsA[tid];
        }

        int? b = default;
        if (hasB[tid] != 0)
        {
            b = valsB[tid];
        }

        int? sum = HelperLiftedAdd(a, b);
        int sumVal = sum ?? -12345;

        bool? ba = default;
        if (hasA[tid] != 0)
        {
            ba = (valsA[tid] & 1) != 0;
        }

        bool? bb = default;
        if (hasB[tid] != 0)
        {
            bb = (valsB[tid] & 1) != 0;
        }

        bool? kAnd = HelperKleeneAnd(ba, bb);
        bool? kOr = HelperKleeneOr(ba, bb);

        int andCode = kAnd.HasValue ? (kAnd.Value ? 2 : 1) : 0;
        int orCode = kOr.HasValue ? (kOr.Value ? 2 : 1) : 0;

        int o = tid * 4;
        r[o + 0] = sum.HasValue ? 1 : 0;
        r[o + 1] = sumVal;
        r[o + 2] = andCode;
        r[o + 3] = orCode;
    }

    [GpuKernel]
    public static void NullableFloatCoalesceWithNaN(int[] hasA, float[] valsA, float[] fallbacks, float[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= hasA.Length)
        {
            return;
        }

        // A `float?` wrapping `NaN` has `HasValue == true`, so `a ?? fallback` must return `NaN`, not `fallback`.
        float? a = default;
        if (hasA[tid] != 0)
        {
            a = valsA[tid];
        }

        r[tid] = a ?? fallbacks[tid];
    }

    /// <summary>
    /// Reproduces #998: Null-coalescing <c>(a ?? b) ?? fallback</c> where <c>a</c> is <c>int?</c> and
    /// <c>b</c> is a narrower nullable integer type (<c>short?</c> or <c>ushort?</c>) that implicitly widens to
    /// <c>int?</c> in C#. In C#, <c>a ?? b</c> has type <c>int?</c> and preserves the full 32-bit signed value of
    /// <c>a</c>. In Curius (<c>NullRepresentation.AppendCoalesce</c>), the raw C++ ternary
    /// <c>__curius_coalesce_tmp.HasValue ? __curius_coalesce_tmp.Value : b</c> has true branch <c>int</c> and false
    /// branch <c>System_Nullable&lt;short&gt;</c> (or <c>System_Nullable&lt;unsigned short&gt;</c>); C++ converts the
    /// <c>int</c> true branch into the narrower <c>System_Nullable&lt;...&gt;</c>, truncating <c>a.Value</c> to 16 bits!
    /// </summary>
    [GpuKernel]
    public static void CoalesceWiderNullableWithNarrowerNullable(
        WiderWithNarrowerNullableOperands operands,
        int[] results)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= operands.WidePresence.Length)
        {
            return;
        }

        var hasA = operands.WidePresence;
        var valsA = operands.WideValues;
        var hasB = operands.NarrowPresence;
        var valsB = operands.NarrowSignedValues;
        var uValsB = operands.NarrowUnsignedValues;
        var r = results;

        int? a = default;
        if (hasA[tid] != 0)
        {
            a = valsA[tid];
        }

        short? b = default;
        ushort? ub = default;
        if (hasB[tid] != 0)
        {
            b = valsB[tid];
            ub = uValsB[tid];
        }

        int o = tid * 2;
        r[o + 0] = (a ?? b) ?? -1;
        r[o + 1] = (a ?? ub) ?? -1;
    }

    // -------------------------------------------------------------------------
    // #998: Empty stack-allocated span local (stackalloc int[0] and []) compared to null
    // In C#, stackalloc int[0] and [] produce an empty Span<int> where (s == null) is true and (s != null) is false.
    // Curius's NullRepresentation.AppendNullTest checks StackArrayLocals.IsStackArrayReference without checking
    // length == 0, emitting the constant 'false' for (s == null) and 'true' for (s != null).
    // -------------------------------------------------------------------------
    [GpuKernel]
    public static void EmptyStackSpanNullComparisonReproKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Span<int> sZero = stackalloc int[0];
        Span<int> sCol = [];
        Span<int> sDef = default;

        int col = t * 4;
        dst[col + 0] = sZero == null ? 1 : 0;
        dst[col + 1] = sZero != null ? 1 : 0;
        dst[col + 2] = sCol == null ? 1 : 0;
        dst[col + 3] = (sCol != null ? 10 : 0) + (sDef == null ? 1 : 0) + (a[t] & 0);
    }

    // -------------------------------------------------------------------------
    // #998: Nullable array-like struct (Memory<int>?, ArraySegment<int>?) wrapping default(T)
    // In C#, converting default(Memory<int>) or default(ArraySegment<int>) to Memory<int>? / ArraySegment<int>?
    // constructs a Nullable<T> with HasValue == true, so `is null` and `== null` are false, while `is not null`,
    // `!= null`, and `.HasValue` are true.
    // Curius erases Nullable<T> for array-like value types to CuriusArray<T> (UnwrapNullableArrayLike) and tests
    // `.data == nullptr`, which evaluates to true for default(Memory<int>) / default(ArraySegment<int>).
    // -------------------------------------------------------------------------
    [GpuKernel]
    public static void NullableArrayLikeDefaultValueNullCheckReproKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Memory<int> emptyMem = default;
        Memory<int>? nonNullEmptyMem = emptyMem;

        ArraySegment<int> emptySeg = default;
        ArraySegment<int>? nonNullEmptySeg = emptySeg;

        int col = t * 4;
        dst[col + 0] = nonNullEmptyMem is null ? 1 : 0;
        dst[col + 1] = nonNullEmptyMem is not null ? 1 : 0;
        dst[col + 2] = (nonNullEmptyMem == null ? 1 : 0) + (nonNullEmptyMem != null ? 10 : 0) + (nonNullEmptyMem.HasValue ? 100 : 0);
        dst[col + 3] = (nonNullEmptySeg is null ? 1 : 0) + (nonNullEmptySeg is not null ? 10 : 0) + (nonNullEmptySeg.HasValue ? 100 : 0) + (a[t] & 0);
    }

    // -------------------------------------------------------------------------
    // #998: Null-coalescing (??) on narrow Nullable<T> (byte?, ushort?, sbyte?) under var
    // In C#, `mb ?? 0` (where mb is byte? and 0 is a constant in 0..255) has type byte, `mus ?? 0` has type ushort,
    // and `mb ?? usv` (byte? ?? ushort) has type ushort.
    // NullRepresentation.AppendCoalesce emits `return tmp.HasValue ? tmp.Value : right;` in an untyped lambda, where
    // C++ `?:` promotes `unsigned char` / `unsigned short` mixed with `int` or with each other to `int`. Under `var`,
    // incrementing overflows past 255/65535 into int instead of wrapping in byte/ushort.
    // -------------------------------------------------------------------------
    [GpuKernel]
    public static void NarrowNullableCoalesceVarPromotionReproKernel(
        NarrowCoalescePromotionOperands operands,
        int[] results,
        int rowCount)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= rowCount)
        {
            return;
        }

        var conds = operands.Conditions;
        var ba = operands.ByteValues;
        var usa = operands.UInt16Values;
        var dst = results;

        int c = conds[t];
        byte? mb = (c & 1) == 0 ? new byte?(255) : new byte?(ba[t]);
        var x = mb ?? 0;
        x++;

        ushort? mus = (c & 2) == 0 ? new ushort?(65535) : new ushort?(usa[t]);
        var y = mus ?? 0;
        y++;

        byte? mbNullForMax = (c & 4) == 0 ? new byte?() : new byte?(255);
        ushort usMax = 65535;
        var z = mbNullForMax ?? usMax;
        z++;

        int col = t * 3;
        dst[col + 0] = x;
        dst[col + 1] = y;
        dst[col + 2] = z;
    }

    // -------------------------------------------------------------------------
    // #1045 Items 1 & 2: Memory<T>? device parameter and local representation
    // -------------------------------------------------------------------------
    [GpuDeviceFunction]
    public static int HelperWithNullableMemory(Memory<int>? p)
    {
        Memory<int>? m = p;
        return (m == null ? 1 : 0) + (m.HasValue ? 10 : 0);
    }

    [GpuKernel]
    public static void NullableMemoryParamAndLocalReproKernel(int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Memory<int>? nullMem = null;
        int rNull = HelperWithNullableMemory(nullMem);

        Memory<int> empty = default;
        Memory<int>? nonNullMem = empty;
        int rNonNull = HelperWithNullableMemory(nonNullMem);

        int col = t * 2;
        dst[col + 0] = rNull;
        dst[col + 1] = rNonNull;
    }

    [GpuKernel]
    public static void NullableMemoryKernelParamToLocalReproKernel(Memory<int>? bias, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Memory<int>? m = bias;
        dst[t * 2 + 0] = m == null ? 1 : 0;
        dst[t * 2 + 1] = m.HasValue ? 1 : 0;
    }

    // -------------------------------------------------------------------------
    // #1045 Item 3: Lifted double? to int? cast
    // -------------------------------------------------------------------------
    [GpuKernel]
    public static void LiftedDoubleToNullableIntCastReproKernel(double[] src, int[] conds, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        double? d = (conds[t] & 1) == 0 ? (double?)null : new double?(src[t]);
        int? i = (int?)d;

        int col = t * 2;
        dst[col + 0] = i == null ? 1 : 0;
        dst[col + 1] = i.HasValue ? i.Value : -999;
    }

    // -------------------------------------------------------------------------
    // The value of ??= inside an expression: the underlying type when the right side converts to it, the nullable type
    // otherwise. One device function per column; bit k of c says whether the target of case k starts non-null.
    // -------------------------------------------------------------------------

    // int? ??= int on a struct field, its int value an operand of ^
    [GpuDeviceFunction]
    public static int CoalesceAssignmentXorOfValue(int c, int v)
    {
        DiffNullablePairHolder holder = default;
        if ((c & 1) != 0)
        {
            holder.First = v - 3;
        }

        return (holder.First ??= v + 11) ^ v;
    }

    // int? ??= int? keeps the nullable type
    [GpuDeviceFunction]
    public static int CoalesceAssignmentNullableValue(int c, int v)
    {
        int? a = default;
        if ((c & 2) != 0)
        {
            a = v * 3;
        }

        int? b = default;
        if ((c & 4) != 0)
        {
            b = v + 7;
        }

        int? kept = a ??= b;
        return kept.HasValue ? kept.Value : -999;
    }

    // Nested ??=, both values int
    [GpuDeviceFunction]
    public static int CoalesceAssignmentNestedValue(int c, int v)
    {
        int? b = default;
        if ((c & 4) != 0)
        {
            b = v + 7;
        }

        int? outer = default;
        if ((c & 8) != 0)
        {
            outer = v >> 2;
        }

        return (outer ??= (b ??= v - 5)) * 2;
    }

    // long? ??= int converts the right side to long
    [GpuDeviceFunction]
    public static long CoalesceAssignmentWidenedValue(int c, int v)
    {
        long? wide = default;
        if ((c & 16) != 0)
        {
            wide = (long)v << 33;
        }

        return (wide ??= v) + 1L;
    }

    // byte? ??= byte, the byte value promoted to int by +
    [GpuDeviceFunction]
    public static int CoalesceAssignmentPromotedValue(int c, int v)
    {
        byte? small = default;
        if ((c & 32) != 0)
        {
            small = (byte)v;
        }

        return (small ??= (byte)(v >> 8)) + 1000;
    }

    // The value is read before a later operand writes the target
    [GpuDeviceFunction]
    public static int CoalesceAssignmentValueBeforeWrite(int c, int v)
    {
        DiffNullablePairHolder holder = default;
        if ((c & 64) != 0)
        {
            holder.Second = v ^ 0x55;
        }

        return (holder.Second ??= v) + (holder.Second = v + 1).Value;
    }

    [GpuKernel]
    public static void CoalesceAssignmentValueKernel(int[] conds, int[] vals, long[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int c = conds[t];
        int v = vals[t];
        int col = t * 6;
        dst[col + 0] = CoalesceAssignmentXorOfValue(c, v);
        dst[col + 1] = CoalesceAssignmentNullableValue(c, v);
        dst[col + 2] = CoalesceAssignmentNestedValue(c, v);
        dst[col + 3] = CoalesceAssignmentWidenedValue(c, v);
        dst[col + 4] = CoalesceAssignmentPromotedValue(c, v);
        dst[col + 5] = CoalesceAssignmentValueBeforeWrite(c, v);
    }
#pragma warning disable CS8600, CS8602 // Null casts to an array type and null tests of an array are under test
    // -------------------------------------------------------------------------
    // A null literal cast to an array type: the empty view, whose data is null
    // -------------------------------------------------------------------------
    [GpuKernel]
    public static void NullLiteralCastToArrayKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int[] cast = (int[])null!;
        int[] picked = a[t] > 0 ? (int[])null! : a;
        int[] parenthesized = ((int[])(null))!;
        int[] viaCoalesce = (int[]?)null ?? a;
        int[] fromDefault = (int[]?)default;
        int[] fromDefaultExpression = (int[]?)default(int[]);

        int col = t * 6;
        dst[col + 0] = cast == null ? 1 : 0;
        dst[col + 1] = picked == null ? 1 : 0;
        dst[col + 2] = parenthesized == null ? 1 : 0;
        dst[col + 3] = viaCoalesce.Length == a.Length ? 1 : 0;
        dst[col + 4] = fromDefault == null ? 1 : 0;
        dst[col + 5] = fromDefaultExpression == null ? 1 : 0;
    }

    // -------------------------------------------------------------------------
    // An empty array from the host is not null: a null array is told apart by its data pointer, so the empty array must
    // reach the device with a data pointer
    // -------------------------------------------------------------------------
    [GpuKernel]
    public static void EmptyArrayIsNotNullKernel(int[] empty, int[] other, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        bool isNull = empty == null;
        bool isNullPattern = empty is null;
        int[] chosen = empty ?? other;
        Span<int> slice = other.AsSpan(0, 0);

        int col = t * 6;
        dst[col + 0] = isNull ? 1 : 0;
        dst[col + 1] = isNullPattern ? 1 : 0;
        dst[col + 2] = chosen.Length;
        dst[col + 3] = empty.Length;
        dst[col + 4] = slice.Length;
        dst[col + 5] = slice == null ? 1 : 0;
    }
#pragma warning restore CS8600, CS8602
}
