#nullable enable
using System.Collections.Generic;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.Shared.Syntax;

namespace Kassyi.Curius.Tests.Shared.Runtime;

public enum CheckedSmallEnum : byte
{
    Low = 0,
    High = 200
}

/// <summary>A struct with an explicit conversion from int: a cast from long narrows to int before it.</summary>
public struct CheckedWide
{
    public int Value;

    public static explicit operator CheckedWide(int value) => new() { Value = value };
}

// Each kernel does one operation in a checked context on the elements its thread index names, so that a test gives it
// the values in range and the values at the edge of the type
[SkipSnapshotConsistency("Executed on every path by CheckedArithmeticTests, which check each result and each overflow")]
public static partial class CheckedArithmeticKernels
{
    [GpuKernel]
    public static void AddIntKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] + b[i]);
    }

    [GpuKernel]
    public static void AddLongKernel(long[] a, long[] b, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] + b[i]);
    }

    [GpuKernel]
    public static void AddUIntKernel(uint[] a, uint[] b, uint[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] + b[i]);
    }

    [GpuKernel]
    public static void AddULongKernel(ulong[] a, ulong[] b, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] + b[i]);
    }

    [GpuKernel]
    public static void SubtractIntKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] - b[i]);
    }

    [GpuKernel]
    public static void SubtractUIntKernel(uint[] a, uint[] b, uint[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] - b[i]);
    }

    [GpuKernel]
    public static void SubtractULongKernel(ulong[] a, ulong[] b, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] - b[i]);
    }

    [GpuKernel]
    public static void MultiplyIntKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] * b[i]);
    }

    [GpuKernel]
    public static void MultiplyLongKernel(long[] a, long[] b, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] * b[i]);
    }

    [GpuKernel]
    public static void MultiplyUIntKernel(uint[] a, uint[] b, uint[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] * b[i]);
    }

    [GpuKernel]
    public static void MultiplyULongKernel(ulong[] a, ulong[] b, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] * b[i]);
    }

    [GpuKernel]
    public static void NegateIntKernel(int[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(-a[i]);
    }

    [GpuKernel]
    public static void NegateLongKernel(long[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(-a[i]);
    }

    [GpuKernel]
    public static void DivideIntKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] / b[i]);
    }

    [GpuKernel]
    public static void RemainderIntKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] % b[i]);
    }

    [GpuKernel]
    public static void DivideLongKernel(long[] a, long[] b, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] / b[i]);
    }

    [GpuKernel]
    public static void RemainderLongKernel(long[] a, long[] b, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked(a[i] % b[i]);
    }

    // x++ and x-- on int, then the same for byte, whose result is computed in int and throws when it is narrowed
    [GpuKernel]
    public static void IncrementIntKernel(int[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            int x = a[i];
            x++;
            o[i] = x;
        }
    }

    [GpuKernel]
    public static void DecrementIntKernel(int[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            int x = a[i];
            --x;
            o[i] = x;
        }
    }

    [GpuKernel]
    public static void IncrementByteKernel(byte[] a, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            byte x = a[i];
            x++;
            o[i] = x;
        }
    }

    [GpuKernel]
    public static void DecrementSByteKernel(sbyte[] a, sbyte[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            sbyte x = a[i];
            --x;
            o[i] = x;
        }
    }

    // The old value of a postfix step is the value read, and the new one is stored: the step back is not a second check
    [GpuKernel]
    public static void PostfixIncrementKernel(int[] a, int[] old, int[] updated)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            int x = a[i];
            old[i] = x++;
            updated[i] = x;
        }
    }

    [GpuKernel]
    public static void PostfixIncrementUIntKernel(uint[] a, uint[] old, uint[] updated)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            uint x = a[i];
            old[i] = x++;
            updated[i] = x;
        }
    }

    [GpuKernel]
    public static void PostfixIncrementByteKernel(byte[] a, byte[] old, byte[] updated)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            byte x = a[i];
            old[i] = x++;
            updated[i] = x;
        }
    }

    [GpuKernel]
    public static void CompoundAddShortKernel(short[] a, short[] b)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            a[i] += b[i];
        }
    }

    [GpuKernel]
    public static void CompoundAddIntKernel(int[] a, int[] b)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            a[i] += b[i];
        }
    }

    [GpuKernel]
    public static void CompoundMultiplyByteKernel(byte[] a, byte[] b)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            a[i] *= b[i];
        }
    }

    [GpuKernel]
    public static void CompoundShiftByteKernel(byte[] a)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            a[i] <<= 1;
        }
    }

    [GpuKernel]
    public static void CompoundDivideShortKernel(short[] a, short[] b)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            a[i] /= b[i];
        }
    }

    // A constant divisor needs no divisor check, but MinValue / -1 still overflows the narrow target. The target is a
    // local: an array element takes the sequenced form for its index check, which narrows with a check already
    [GpuKernel]
    public static void CompoundDivideShortByMinusOneKernel(short[] a)
    {
        int i = (int)ThreadIndex.X;
        short s = a[i];
        checked
        {
            s /= -1;
        }

        a[i] = s;
    }

    [GpuKernel]
    public static void CompoundDivideSByteByMinusOneKernel(sbyte[] a)
    {
        int i = (int)ThreadIndex.X;
        sbyte s = a[i];
        checked
        {
            s /= -1;
        }

        a[i] = s;
    }

    // The target is its own value: a[i] += a[i] reads and writes the same element
    [GpuKernel]
    public static void CompoundSelfAliasKernel(int[] a)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            a[i] += a[i];
        }
    }

    [GpuKernel]
    public static void NarrowToShortKernel(int[] a, short[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((short)a[i]);
    }

    [GpuKernel]
    public static void NarrowToByteKernel(int[] a, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((byte)a[i]);
    }

    [GpuKernel]
    public static void NarrowToSByteKernel(int[] a, sbyte[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((sbyte)a[i]);
    }

    [GpuKernel]
    public static void NarrowToCharKernel(int[] a, char[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((char)a[i]);
    }

    [GpuKernel]
    public static void IntToUIntKernel(int[] a, uint[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((uint)a[i]);
    }

    [GpuKernel]
    public static void UIntToIntKernel(uint[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((int)a[i]);
    }

    [GpuKernel]
    public static void LongToIntKernel(long[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((int)a[i]);
    }

    [GpuKernel]
    public static void ULongToLongKernel(ulong[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((long)a[i]);
    }

    [GpuKernel]
    public static void LongToULongKernel(long[] a, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((ulong)a[i]);
    }

    [GpuKernel]
    public static void WideningKernel(int[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((long)a[i]);
    }

    [GpuKernel]
    public static void EnumConversionKernel(int[] a, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = (byte)checked((CheckedSmallEnum)a[i]);
    }

    // Arithmetic on a byte enum computes in int and narrows the result to the enum, which throws in a checked context
    // when it does not fit (checked(High + 60) is 260), as .NET does
    [GpuKernel]
    public static void EnumAddKernel(byte[] a, byte[] b, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        var e = (CheckedSmallEnum)a[i];
        o[i] = (byte)checked(e + b[i]);
    }

    [GpuKernel]
    public static void EnumDifferenceKernel(byte[] a, byte[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        var e = (CheckedSmallEnum)a[i];
        var f = (CheckedSmallEnum)b[i];
        o[i] = checked(e - f);
    }

    [GpuKernel]
    public static void EnumStepKernel(byte[] a, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        var e = (CheckedSmallEnum)a[i];
        checked
        {
            e++;
        }

        o[i] = (byte)e;
    }

    [GpuKernel]
    public static void EnumCompoundKernel(byte[] a, byte[] b, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        var e = (CheckedSmallEnum)a[i];
        checked
        {
            e += b[i];
        }

        o[i] = (byte)e;
    }

    [GpuKernel]
    public static void FloatToIntKernel(float[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((int)a[i]);
    }

    [GpuKernel]
    public static void FloatToByteKernel(float[] a, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((byte)a[i]);
    }

    [GpuKernel]
    public static void DoubleToIntKernel(double[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((int)a[i]);
    }

    [GpuKernel]
    public static void DoubleToLongKernel(double[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((long)a[i]);
    }

    [GpuKernel]
    public static void DoubleToULongKernel(double[] a, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((ulong)a[i]);
    }

    [GpuKernel]
    public static void FloatToLongKernel(float[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = checked((long)a[i]);
    }

    // unchecked inside checked wraps; the same inside a checked block
    [GpuKernel]
    public static void UncheckedInsideCheckedKernel(int[] a, int[] b, int[] o, int[] remainder)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            o[i] = unchecked(a[i] + b[i]);
            remainder[i] = unchecked(a[i] % b[i]);
        }
    }

    [GpuKernel]
    public static void UncheckedBlockInsideCheckedKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            unchecked
            {
                o[i] = a[i] * b[i];
            }
        }
    }

    // In a device function, which has no error site table, the message names the place of the operation
    [GpuKernel]
    public static void DeviceFunctionAddKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        o[i] = AddChecked(a[i], b[i]);
    }

    [GpuDeviceFunction]
    private static int AddChecked(int a, int b) => checked(a + b);

    // The context is the lexical one: a callee with no marker is unchecked, whatever its caller is
    [GpuKernel]
    public static void CalleeIsNotCheckedKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            o[i] = AddUnchecked(a[i], b[i]);
        }
    }

    [GpuDeviceFunction]
    private static int AddUnchecked(int a, int b) => a + b;

    // Every element is converted to byte, which throws for 256 and -1
    [GpuKernel]
    public static void ForEachByteKernel(int[] a, int[] o)
    {
        checked
        {
            int sum = 0;
            foreach (byte b in a)
            {
                sum += b;
            }

            o[0] = sum;
        }
    }

    // The statements after the barrier stay in the checked block
    [GpuKernel]
    public static void CheckedBlockAcrossBarrierKernel(int[] a, int[] b, int[] first, int[] second)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            first[i] = a[i] + 1;
            Gpu.SyncThreads();
            second[i] = a[i] + b[i];
        }
    }

    // A local function declared in the checked block is checked
    [GpuKernel]
    public static void CheckedLocalFunctionKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            static int Add(int x, int y) => x + y;
            o[i] = Add(a[i], b[i]);
        }
    }

    // The loop counter of a bounded loop needs no check
    [GpuKernel]
    public static void CheckedBoundedLoopKernel(int[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        checked
        {
            int sum = 0;
            for (int k = 0; k < 4; k++)
            {
                sum += a[i];
            }

            o[i] = sum;
        }
    }

    // A checked block around a yield: the iterator body is expanded into the loop that consumes it, and the block
    // still sets the context of the sum
    [GpuDeviceFunction]
    public static IEnumerable<int> CheckedRange(int start, int count)
    {
        for (int k = 0; k < count; k++)
        {
            checked
            {
                yield return start + k;
            }
        }
    }

    [GpuKernel]
    public static void CheckedIteratorSumKernel(int[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        int sum = 0;
        foreach (var x in CheckedRange(a[i], 3))
        {
            sum += x;
        }

        o[i] = sum;
    }

    // --- nint and nuint compute in long and ulong: a checked context checks them like those ---

    [GpuKernel]
    public static void NIntCompoundAddKernel(long[] a, long[] b, long[] o)
    {
        int i = (int)ThreadIndex.X;
        nint n = (nint)a[i];
        checked
        {
            n += (nint)b[i];
        }

        o[i] = n;
    }

    [GpuKernel]
    public static void NUIntCompoundSubtractKernel(ulong[] a, ulong[] b, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        nuint n = (nuint)a[i];
        checked
        {
            n -= (nuint)b[i];
        }

        o[i] = n;
    }

    [GpuKernel]
    public static void NIntCompoundMultiplyKernel(long[] a, long[] b, long[] o)
    {
        int i = (int)ThreadIndex.X;
        nint n = (nint)a[i];
        checked
        {
            n *= (nint)b[i];
        }

        o[i] = n;
    }

    [GpuKernel]
    public static void NUIntDecrementKernel(ulong[] a, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        nuint n = (nuint)a[i];
        checked
        {
            n--;
        }

        o[i] = n;
    }

    [GpuKernel]
    public static void NIntIncrementKernel(long[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        nint n = (nint)a[i];
        checked
        {
            n++;
        }

        o[i] = n;
    }

    [GpuKernel]
    public static void NIntAddKernel(long[] a, long[] b, long[] o)
    {
        int i = (int)ThreadIndex.X;
        nint x = (nint)a[i];
        nint y = (nint)b[i];
        nint r = checked(x + y);
        o[i] = r;
    }

    [GpuKernel]
    public static void NIntToIntKernel(long[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        nint n = (nint)a[i];
        o[i] = checked((int)n);
    }

    [GpuKernel]
    public static void ULongToNIntKernel(ulong[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        nint n = checked((nint)a[i]);
        o[i] = n;
    }

    [GpuKernel]
    public static void IntToNUIntKernel(int[] a, ulong[] o)
    {
        int i = (int)ThreadIndex.X;
        nuint n = checked((nuint)a[i]);
        o[i] = n;
    }

    // --- tuple conversions check each element ---

    [GpuKernel]
    public static void TupleLiteralToByteKernel(int[] a, int[] b, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        var t = checked(((byte, byte))(a[i], b[i]));
        o[i] = (byte)(t.Item1 ^ t.Item2);
    }

    [GpuKernel]
    public static void TupleVariableToByteKernel(int[] a, int[] b, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        (int, int) source = (a[i], b[i]);
        var t = checked(((byte, byte))source);
        o[i] = (byte)(t.Item1 ^ t.Item2);
    }

    [GpuKernel]
    public static void TupleNullableToByteKernel(int[] a, int[] b, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        (int, int)? source = (a[i], b[i]);
        var t = checked(((byte, byte)?)source);
        o[i] = (byte)(t.Value.Item1 ^ t.Value.Item2);
    }

    [GpuKernel]
    public static void TupleDeconstructToByteKernel(int[] a, int[] b, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        (int, int) source = (a[i], b[i]);
        checked
        {
            (byte x, byte y) = ((byte, byte))source;
            o[i] = (byte)(x ^ y);
        }
    }

    [GpuKernel]
    public static void TupleDeconstructDiscardToByteKernel(int[] a, int[] b, byte[] o)
    {
        int i = (int)ThreadIndex.X;
        (int, int) source = (a[i], b[i]);
        byte x;
        checked
        {
            (x, _) = ((byte, byte))source;
        }

        o[i] = x;
    }

    // --- a user-defined conversion has an explicit numeric conversion before it (long to int) ---

    [GpuKernel]
    public static void UserConversionNarrowedBeforeKernel(long[] a, int[] o)
    {
        int i = (int)ThreadIndex.X;
        long l = a[i];
        CheckedWide wide = checked((CheckedWide)l);
        o[i] = wide.Value;
    }
#pragma warning disable CS8629 // Value of the converted foreach variable, whose element is never null, is under test
    [GpuKernel]
    public static void ForEachNullableByteKernel(long[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        int?[] elements = new int?[1];
        elements[0] = (int)a[i];
        long sum = 0;
        checked
        {
            foreach (byte? element in elements)
            {
                sum += element.Value;
            }
        }

        o[i] = sum;
    }
#pragma warning restore CS8629
    [GpuKernel]
    public static void ForEachTupleByteKernel(long[] a, long[] o)
    {
        int i = (int)ThreadIndex.X;
        (int, int)[] elements = new (int, int)[1];
        elements[0] = ((int)a[i], 1);
        long sum = 0;
        checked
        {
            foreach ((byte, byte) element in elements)
            {
                sum += element.Item1 + element.Item2;
            }
        }

        o[i] = sum;
    }

    // The target of a compound assignment to an element of a segment is evaluated once, and the narrowing is checked
    [GpuKernel]
    public static void SegmentCompoundAddKernel(ArraySegment<byte> segment, int[] c)
    {
        int k = 0;
        checked
        {
            segment[k++] += (byte)c[0];
        }

        c[1] = k;
    }

    [GpuKernel]
    public static void SegmentCompoundShiftKernel(ArraySegment<byte> segment, int[] c)
    {
        int k = 0;
        checked
        {
            segment[k++] <<= c[0]++;
        }

        c[1] = k;
    }

    [GpuKernel]
    public static void TruthOfCheckedSumKernel(int[] a, int[] b, int[] o)
    {
        int i = (int)ThreadIndex.X;
        // The sum is checked inside the call of operator true, which is also what the condition tests
        TruthValue sum = new(checked(a[i] + b[i]));
        if (sum)
        {
            o[i] = 1;
        }
        else
        {
            o[i] = checked(sum.Value - 1);
        }
    }
}
