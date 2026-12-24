#nullable enable
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

// Reads and writes of views, structs and nullable values at odd and even offsets of packed structs
namespace Kassyi.Curius.Tests.TestCases.Layout;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public partial struct OddHolder
{
    public byte B;
    public int[] A;

    [GpuDeviceFunction]
    public readonly int First() => A[0];
}

public struct OddInner { public int T; public int[] A; }

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct OddNest { public byte B; public OddInner In; }

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct EvenHolder { public long L; public int[] A; }

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct OddNullable { public byte B; public int? M; }

public struct OddPair { public int X; public int Y; }

public struct OddBag { public int Tag; public int[] Data; }

[InlineArray(3)]
public struct OddInts { private int _element; }

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct OddOptional
{
    public byte B;
    public OddPair? P;
    public OddBag? Bag;
    public OddInts Arr;
}

[SkipSnapshotConsistency("UnalignedValueReadSourceTests checks the generated C++")]
public static partial class CopyKernels
{
    [GpuDeviceFunction]
    public static int ValueOfPair(in OddOptional d)
    {
        var v = d.P.Value;
        return v.X;
    }

    [GpuKernel]
    public static void BagKernel(OddOptional[] p, int[] o)
    {
        o[0] = p[0].Bag.Value.Data[0];
    }

    [GpuDeviceFunction]
    public static int SumOfArr(in OddOptional d)
    {
        int sum = 0;
        foreach (var v in d.Arr)
        {
            sum += v;
        }

        return sum;
    }

    [GpuKernel]
    public static void RefForEachKernel(OddOptional[] p)
    {
        foreach (ref var x in p[0].Arr)
        {
            x += 1;
        }
    }

    [GpuDeviceFunction]
    public static int ReadByValue(OddHolder h) => h.A[0];

    [GpuKernel]
    public static void NestedKernel(OddNest[] p, int[] o)
    {
        o[0] = p[0].In.A[0];
    }

    [GpuKernel]
    public static void TemporaryKernel(int[] q, int[] o)
    {
        o[0] = new OddHolder { B = 1, A = q }.A[0];
    }

    [GpuKernel]
    public static void ValueArgumentKernel(OddHolder[] p, int[] o)
    {
        o[0] = ReadByValue(p[0]);
    }

    [GpuKernel]
    public static void CoalesceAssignKernel(OddNullable[] d, int[] o)
    {
        o[0] = d[0].M ??= 8;
    }

    [GpuKernel]
    public static void OddKernel(OddHolder[] p, int[] o)
    {
        o[0] = p[0].A[0];
    }

    [GpuKernel]
    public static void EvenKernel(EvenHolder[] p, int[] o)
    {
        o[0] = p[0].A[0];
    }

    [GpuKernel]
    public static void AssignKernel(OddHolder[] p, OddHolder[] q)
    {
        p[0].A = q[0].A;
    }
}
