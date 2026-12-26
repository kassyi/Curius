#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct that holds the address of an element of the array it was made from.</summary>
public unsafe struct ElementAddress
{
    public int* Address;
}

/// <summary>
/// Functions that take an <c>int</c> by reference, which a call written on a receiver does not show.
/// </summary>
internal static partial class ReferenceWithoutKeywordExtensions
{
    [GpuDeviceFunction]
    public static void Inc(this ref int x) => x++;

    [GpuDeviceFunction]
    public static int IncAndGet(this ref int x) => ++x;

    [GpuDeviceFunction]
    public static int Peek(this ref int x) => x;

    [GpuDeviceFunction]
    public static int PeekIn(this in int x) => x;

    [GpuDeviceFunction]
    public static ref int Same(this ref int x) => ref x;

    [GpuDeviceFunction]
    public static ref int Pick(this ref int x, int[] other) => ref other[x];

    [GpuDeviceFunction]
    public static ref int PickIn(this in int x, int[] other) => ref other[x];

    [GpuDeviceFunction]
    public static ref int PickEither(this ref int x, int[] other) => ref (x > 5 ? ref x : ref other[x]);

    [GpuDeviceFunction]
    public static ref int PickThroughCall(this ref int x, int[] other) => ref x.Pick(other);

    [GpuDeviceFunction]
    public static unsafe ElementAddress AddressIn(this ref int x, int[] other)
    {
        fixed (int* address = &other[x])
        {
            return new ElementAddress { Address = address };
        }
    }
}

/// <summary>
/// Kernels whose <c>Gpu.ForUnroll</c> body takes a reference to its loop variable without a keyword at the call. In C#
/// the variable belongs to one iteration, so a change is seen by the rest of the body and not by the loop. The sum of
/// what the body reads goes to the element of the thread in <c>o</c>.
/// </summary>
public static partial class UnrollReferenceDifferentialKernels
{
    [GpuKernel]
    public static void ChangeAfterReadKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(0, 4, i =>
        {
            s = s * 10 + i;
            i.Inc();
        });
        o[ThreadIndex.X] = s;
    }

    [GpuKernel]
    public static void ChangeBeforeReadKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(-1, 4, i =>
        {
            i.Inc();
            s = s * 10 + i;
        });
        o[ThreadIndex.X] = s;
    }

    [GpuKernel]
    public static void ReadsKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(0, 3, i => s += i.Peek() * 100 + i.PeekIn() * 10 + ReferenceWithoutKeywordExtensions.PeekIn(i));
        o[ThreadIndex.X] = s;
    }

    // An in argument is the only reference to the variable
    [GpuKernel]
    public static void InArgumentKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(0, 4, i => s = s * 10 + ReferenceWithoutKeywordExtensions.PeekIn(i));
        o[ThreadIndex.X] = s;
    }

    [GpuKernel]
    public static void RefLocalKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(0, 4, i =>
        {
            ref int r = ref i;
            s = s * 10 + r;
            r += 2;
            s = s * 10 + i;
        });
        o[ThreadIndex.X] = s;
    }

    // The variable lives across the barrier, and the loop does not see its change
    [GpuKernel]
    public static void AcrossBarrierKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int s = 0;
        Gpu.ForUnroll(0, 4, i =>
        {
            i.Inc();
            Gpu.SyncThreads();
            s = s * 10 + i;
            i.Inc();
            Gpu.SyncThreads();
            s = s * 10 + i.Peek();
        });
        o[t] = s + t;
    }

    [GpuKernel]
    public static void NestedKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(0, 3, i =>
        {
            Gpu.ForUnroll(0, 2, j =>
            {
                j.Inc();
                s = s * 3 + i + j;
                i.Inc();
            });
            s = s * 3 + i;
        });
        o[ThreadIndex.X] = s;
    }

    [GpuKernel]
    public static void NestedAcrossBarrierKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(0, 3, i =>
        {
            Gpu.ForUnroll(0, 2, j =>
            {
                j.Inc();
                Gpu.SyncThreads();
                s = s * 3 + i + j;
                i.Inc();
            });
            s = s * 3 + i;
        });
        o[ThreadIndex.X] = s;
    }

    // The inner lambda changes the variable that the body reads after it
    [GpuKernel]
    public static void CapturedKernel(int[] o)
    {
        int s = 0;
        Gpu.ForUnroll(0, 4, i =>
        {
            Action step = () => i.Inc();
            step();
            step();
            s = s * 10 + i;
        });
        o[ThreadIndex.X] = s;
    }

    // The changed variable as an index and as the distance of a shuffle
    [GpuKernel]
    public static void ChangedIndexKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] values = new int[5];
        values[1] = 1;
        values[2] = 20;
        values[3] = 300;
        values[4] = 4000;
        int s = 0;
        Gpu.ForUnroll(0, 4, i =>
        {
            i.Inc();
            s += values[i] + Warp.ShuffleXorSync(0xFFFFFFFFu, t, i);
        });
        o[t] = s;
    }

    [GpuKernel]
    public static void GridStrideKernel(int[] o)
    {
        int s = 0;
        Gpu.GridStrideLoop(64, i =>
        {
            i.Inc();
            s += i + i.Peek();
        });
        o[ThreadIndex.X] = s;
    }
}

/// <summary>
/// Kernels that pass an element of a stack array by reference without a keyword to a function that returns a reference
/// to something else, or that use the returned reference while the array lives: neither is an escape.
/// </summary>
public static partial class ReturnedReferenceDifferentialKernels
{
    [GpuDeviceFunction]
    private static ref int Receiver(int[] o)
    {
        int[] a = [1, 2];
        return ref a[0].Pick(o);
    }

    [GpuDeviceFunction]
    private static ref int InReceiver(int[] o)
    {
        int[] a = [1, 2];
        return ref a[0].PickIn(o);
    }

    [GpuDeviceFunction]
    private static ref int InArgument(int[] o)
    {
        int[] a = [1, 2];
        return ref ReferenceWithoutKeywordExtensions.PickIn(a[0], o);
    }

    [GpuDeviceFunction]
    private static ref int Either(int[] o)
    {
        int[] a = [1, 2];
        return ref a[0].PickEither(o);
    }

    [GpuDeviceFunction]
    private static ref int ThroughCall(int[] o)
    {
        int[] a = [1, 2];
        return ref a[0].PickThroughCall(o);
    }

    // The reference into the array is replaced before the function returns it
    [GpuDeviceFunction]
    private static ref int Replaced(int[] o)
    {
        int[] a = [1, 2];
        ref int r = ref a[0].Same();
        r = ref o[r];
        return ref r;
    }

    [GpuDeviceFunction]
    private static ElementAddress Holder(int[] o)
    {
        int[] a = [1, 2];
        return a[0].AddressIn(o);
    }

    [GpuKernel]
    public static unsafe void ReturnKernel(int[] o)
    {
        o[1] = 7;
        Receiver(o) += 1;
        InReceiver(o) *= 3;
        InArgument(o) += 1;
        Either(o) *= 3;
        ThroughCall(o) += 1;
        Replaced(o) *= 3;
        *Holder(o).Address += 1;
        o[0] = o[1];
    }

    // The ref local outlives the array, but refers into it only while the array lives
    [GpuKernel]
    public static void InnerScopeKernel(int[] o)
    {
        o[1] = 7;
        ref int r = ref o[2];
        {
            int[] a = [1, 2];
            r = ref a[0].Same();
            r += 4;
            o[3] = a[0];
            r = ref a[1].Pick(o);
        }

        r = 9;
        o[0] = o[2] + o[3];
    }
}
