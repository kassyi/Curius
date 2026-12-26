#nullable enable
using System.Threading;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// Kernels that write the elements of an array, or refer to them, where the array is a field of a packed struct at an
/// offset that 8 does not divide: the reference to the array lies there, the elements in an array of their own.
/// </summary>
public static partial class PackedArrayElementKernels
{
    [GpuKernel]
    public static void UpdateKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].A[0] += k + 100;
        p[k].A[1] <<= 3;
        o[k] = p[k].A[2]++ * 100 + --p[k].A[1];
    }

    [GpuKernel]
    public static void DeconstructionKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        (p[k].A[1], p[k].A[0]) = (p[k].A[0], p[k].A[1]);
    }

    [GpuDeviceFunction]
    private static int ReplaceArray(PackedViewArray[] p, PackedViewArray[] q, int k)
    {
        p[k].A = q[k].A;
        return 1;
    }

    // C# finds the array before the value replaces the field
    [GpuKernel]
    public static void ReplacedByTheValueKernel(PackedViewArray[] p, PackedViewArray[] q, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].A[0] += 6 + ReplaceArray(p, q, k);
        o[k] = p[k].A[0];
    }

    // C# finds the array before the index replaces the field
    [GpuKernel]
    public static void ReplacedByTheIndexKernel(PackedViewArray[] p, PackedViewArray[] q, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].A[ReplaceArray(p, q, k)] = 5;
        o[k] = p[k].A[1];
    }

    [GpuDeviceFunction]
    private static void AddTo(ref int value, int amount)
    {
        value += amount;
    }

    [GpuDeviceFunction]
    private static void Store(out int value, int stored)
    {
        value = stored;
    }

    [GpuDeviceFunction]
    private static int Twice(in int value) => value * 2;

    [GpuKernel]
    public static void ReferenceArgumentKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        AddTo(ref p[k].A[0], 5);
        Store(out p[k].A[1], k + 8);
        o[k] = Twice(in p[k].A[2]);
    }

    // Every thread adds to one element: the element itself is updated, not a copy of it
    [GpuKernel]
    public static void AtomicKernel(PackedViewArray[] p)
    {
        for (int i = 0; i < 100; i++)
        {
            Interlocked.Add(ref p[0].A[1], 3);
        }
    }

    [GpuDeviceFunction]
    private static void WriteThrough(ref PackedViewArray s, int index)
    {
        s.A[index] = 4;
        s.A[1] += 4;
    }

    [GpuKernel]
    public static void RefParameterKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        WriteThrough(ref p[k], k % 3);
    }

    [GpuKernel]
    public static void RefLocalKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        ref PackedViewArray r = ref p[k];
        r.A[k % 3] = 4;
        r.A[1] += 4;
        o[k] = r.A[2];
    }

    // The copy of the struct names the same array
    [GpuKernel]
    public static void LocalKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        var copy = p[k];
        copy.A[0] = 4;
        copy.A[1] += k;
        o[k] = p[k].A[0];
    }

    [GpuKernel]
    public static void NestedKernel(PackedViewNest[] p, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].In.A[1] += k + 5;
        p[k].In.A[2] = p[k].In.A[1]++;
    }

    [GpuKernel]
    public static void PackFourKernel(PackedViewPackFour[] p, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].A[1] += k + 5;
        p[k].A[2] = p[k].A[1]++;
    }
}
