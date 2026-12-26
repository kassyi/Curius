#nullable enable
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct in a <c>Nullable</c> of <see cref="NullableValueDifferentialKernels"/>.</summary>
public partial struct NullableValuePair
{
    public int X;
    public int Y;

    public NullableValuePair(int x, int y)
    {
        X = x;
        Y = y;
    }

    /// <summary>Changes the struct: C# calls it on a copy when the receiver is <c>n.Value</c>.</summary>
    [GpuDeviceFunction]
    public int TakeX()
    {
        int taken = X;
        X = -1;
        return taken;
    }
}

/// <summary>A struct whose conversion to <c>int</c> is explicit.</summary>
public partial struct NullableValueMeters
{
    public int Count;

    [GpuDeviceFunction]
    public static explicit operator int(NullableValueMeters meters) => meters.Count * 2;
}

/// <summary>A <c>Nullable</c> at an odd offset, which no C++ reference may name.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct NullableValuePacked
{
    public byte Tag;
    public int? Number;
    public NullableValuePair? Pair;
}

/// <summary>
/// Kernels that read the value of a <c>Nullable</c> in each form C# checks: <c>n.Value</c> and a conversion that reads
/// it. The value is <c>41</c>, or absent when <c>isNull[k]</c> is not 0. <c>o[1]</c> records a write next to the check.
/// Each kernel runs on one thread.
/// </summary>
#pragma warning disable CS8629 // A read of a Nullable that may be null is what the tests check
public static partial class NullableValueDifferentialKernels
{
    [GpuKernel]
    public static void ValueKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        o[0] = n.Value;
    }

    [GpuKernel]
    public static void CastKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        o[0] = (int)n;
    }

    [GpuKernel]
    public static void WideningCastKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        long wide = (long)n;
        o[0] = (int)(wide + 1);
    }

    [GpuKernel]
    public static void SaturatingCastKernel(int[] o, int[] isNull, int k)
    {
        double? n = isNull[k] != 0 ? null : 1e30;
        o[0] = (int)n;
    }

    [GpuKernel]
    public static void CheckedCastKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        o[0] = checked((byte)n);
    }

    [GpuKernel]
    public static void UserConversionKernel(int[] o, int[] isNull, int k)
    {
        NullableValueMeters? n = isNull[k] != 0 ? null : new NullableValueMeters { Count = 41 };
        o[0] = (int)n;
    }

    [GpuKernel]
    public static void TupleCastKernel(int[] o, int[] isNull, int k)
    {
        (int, int)? n = isNull[k] != 0 ? null : (40, 41);
        (long, long) wide = ((long, long))n;
        o[0] = (int)(wide.Item1 + wide.Item2);
    }

    [GpuKernel]
    public static void TupleElementCastKernel(int[] o, int[] isNull, int k)
    {
        (int?, int) n = (Number(isNull[k]), 1);
        (int, int) read = ((int, int))n;
        o[0] = read.Item1 + read.Item2;
    }

    [GpuKernel]
    public static void StructFieldKernel(int[] o, int[] isNull, int k)
    {
        NullableValuePair? n = Pair(isNull[k]);
        o[0] = n.Value.X + n.Value.Y;
    }

    [GpuKernel]
    public static void MutatingCallKernel(int[] o, int[] isNull, int k)
    {
        NullableValuePair? n = Pair(isNull[k]);
        int first = n.Value.TakeX();
        o[0] = (first * 1000) + n.Value.TakeX();
    }

    [GpuKernel]
    public static void DeviceFunctionKernel(int[] o, int[] isNull, int k) => o[0] = Read(Number(isNull[k]));

    [GpuKernel]
    public static void ReturnedNullableKernel(int[] o, int[] isNull, int k) => o[0] = Number(isNull[k]).Value;

    [GpuKernel]
    public static void InArgumentKernel(int[] o, int[] isNull, int k)
    {
        NullableValuePair? n = Pair(isNull[k]);
        o[0] = SumOf(n.Value);
    }

    // C# makes the write, then throws
    [GpuKernel]
    public static void WriteThenValueKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        o[0] = Note(o) + n.Value;
    }

    // C# throws before the write
    [GpuKernel]
    public static void ValueThenWriteKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        o[0] = n.Value + Note(o);
    }

    [GpuKernel]
    public static void CastThenWriteKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        o[0] = (int)n + Note(o);
    }

    // HasValue is tested, and the value is read only when there is one
    [GpuKernel]
    public static void GuardedKernel(int[] o, int[] isNull, int k)
    {
        int? n = Number(isNull[k]);
        o[0] = n.HasValue ? n.Value : -7;
    }

    [GpuKernel]
    public static void PackedKernel(int[] o, int[] isNull, int k)
    {
        NullableValuePacked packed = default;
        packed.Number = Number(isNull[k]);
        packed.Pair = Pair(isNull[k]);
        o[0] = packed.Number.Value + packed.Pair.Value.Y + (int)packed.Number;
    }

    [GpuKernel]
    public static unsafe void PackedPointerKernel(int[] o, int[] isNull, int k)
    {
        NullableValuePacked packed = default;
        packed.Number = Number(isNull[k]);
        packed.Pair = Pair(isNull[k]);
        NullableValuePacked* p = &packed;
        o[0] = p->Number.Value + p->Pair.Value.Y + (int)p->Number;
    }

    [GpuDeviceFunction]
    private static int? Number(int isNull) => isNull != 0 ? null : 41;

    [GpuDeviceFunction]
    private static NullableValuePair? Pair(int isNull) => isNull != 0 ? null : new NullableValuePair(41, 5);

    [GpuDeviceFunction]
    private static int Read(int? n) => n.Value + (int)n;

    [GpuDeviceFunction]
    private static int SumOf(in NullableValuePair pair) => pair.X + pair.Y;

    [GpuDeviceFunction]
    private static int Note(int[] o)
    {
        o[1] = 7;
        return 1;
    }
}
