using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// CURI0003: integer arithmetic on a nullable value and pointer arithmetic in a checked context have no check yet, so they
// are rejected instead of wrapping. The same forms in an unchecked context, and the forms of a checked context that have
// a check, are accepted.
public static unsafe partial class CheckedUnsupportedFormKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableAddKernel(int[] data)
    {
        int? a = data[0];
        int? b = data[1];
        data[2] = checked(a + b) ?? 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableAddUncheckedKernel(int[] data)
    {
        int? a = data[0];
        int? b = data[1];
        data[2] = (a + b) ?? 0;
        data[3] = unchecked(a * b) ?? 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableStepAndCompoundKernel(int[] data)
    {
        int? a = data[0];
        checked
        {
            a++;
            a += 2;
            data[1] = -a ?? 0;
        }

        data[2] = a ?? 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableNoOverflowKernel(int[] data, float[] values)
    {
        int? a = data[0];
        float? f = values[0];
        bool? t = data[1] > 0;
        checked
        {
            data[2] = (a & 3) ?? 0;
            data[3] = (a << 1) ?? 0;
            data[4] = (a == 1) ? 1 : 0;
            values[1] = (f + f) ?? 0f;
            data[5] = (t & t) == true ? 1 : 0;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableNarrowShiftKernel(byte[] data)
    {
        byte? c = data[0];
        checked
        {
            c <<= 1;
        }

        data[1] = c ?? (byte)0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PointerArithmeticKernel(int[] data)
    {
        int* p = stackalloc int[4];
        int* q = checked(p + 1);
        checked
        {
            p++;
        }

        data[0] = (int)(q - p);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PointerArithmeticUncheckedKernel(int[] data)
    {
        int* p = stackalloc int[4];
        int* q = unchecked(p + 1);
        p++;
        data[0] = (int)(q - p);
    }

    // A user-defined conversion of a nullable value that needs a narrowing conversion before its operator: the generator
    // states CURI0003 (the analyzer reports it at the cast too)
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableUserConversionKernel(long[] data, int[] output)
    {
        long? value = data[0];
        CheckedUnsupportedWide? wide = checked((CheckedUnsupportedWide?)value);
        output[0] = wide?.Value ?? 0;
    }
}

public struct CheckedUnsupportedWide
{
    public int Value;

    public static explicit operator CheckedUnsupportedWide(int value) => new() { Value = value };
}
