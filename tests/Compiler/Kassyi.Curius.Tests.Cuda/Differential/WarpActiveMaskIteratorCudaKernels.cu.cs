// ReSharper disable All
using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cuda.Differential;

/// <summary>
/// Kernels that read <see cref="Warp.ActiveMask()"/> in the body of a <c>foreach</c> over a device iterator: one pass of
/// the loop is one element, so the reads of a loop written in the body, and the reads after a <c>continue</c>, hold the
/// lanes of the same element.
/// </summary>
[SkipSnapshotConsistency("CUDA-only: the managed CPU build breaks a barrier in a foreach over a device iterator, see the test class")]
public static partial class WarpActiveMaskIteratorCudaKernels
{
    [GpuDeviceFunction]
    public static IEnumerable<int> YieldOnce()
    {
        yield return 0;
    }

    [GpuDeviceFunction]
    public static IEnumerable<int> YieldTwice()
    {
        yield return 0;
        yield return 1;
    }

    [GpuDeviceFunction]
    public static IEnumerable<int> CountTo(int count)
    {
        for (int i = 0; i < count; i++)
        {
            yield return i;
        }
    }

    // The trip count of the iterator reads the thread index: the lanes do not pass the foreach together
    [GpuDeviceFunction]
    public static IEnumerable<int> CountToLane()
    {
        for (int i = 0; i < (ThreadIndex.X & 3) + 1; i++)
        {
            yield return i;
        }
    }

    // The goto loop through a constant-trip-count for loop of the nested callable kernels, written in the body of a
    // foreach over an iterator that yields once. Slots: 0,1 header per pass p; 2..5 per-iteration body; 6 after; 7 p
    [GpuKernel]
    public static void IteratorGotoLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldOnce())
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && (t & 3) == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 192] = Warp.ActiveMask();
            result[t + 224] = (uint)p;
        }
    }

    // The same body for each of two elements: the second copy of the body starts its loop again
    [GpuKernel]
    public static void IteratorTwoYieldsGotoLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldTwice())
        {
            int p = -1;
        L1:
            p++;
            result[t + 256 * k + 32 * p] = Warp.ActiveMask();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && (t & 3) == i + 1)
                {
                    goto L1;
                }

                result[t + 256 * k + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
            }

            result[t + 256 * k + 192] = Warp.ActiveMask();
            result[t + 256 * k + 224] = (uint)p;
        }
    }

    // The even lanes skip the first element: the read of that element holds the odd lanes, the read of the second one
    // every lane
    [GpuKernel]
    public static void IteratorContinueKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in CountTo(2))
        {
            if (k == 0 && (t & 1) == 0)
            {
                continue;
            }

            result[t + 32 * k] = Warp.ActiveMask();
        }
    }

    // The same read where the lanes pass a different number of elements
    [GpuKernel]
    public static void IteratorLaneTripCountKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in CountToLane())
        {
            result[t + 32 * k] = Warp.ActiveMask();
        }
    }

    // The goto loop of IteratorGotoLoopKernel in the body of Gpu.SyncGrid, which holds a return: the statement is emitted as a
    // rewritten copy, and the foreach in the copy must still count its element. No lane returns (the block has 32 lanes)
    [GpuKernel(Cooperative = true)]
    public static void IteratorInSyncGridBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (t >= 32)
            {
                return;
            }

            foreach (var k in YieldOnce())
            {
                int p = -1;
            L1:
                p++;
                result[t + 32 * p] = Warp.ActiveMask();
                for (int i = 0; i < 2; i++)
                {
                    if (p < 1 && (t & 3) == i + 1)
                    {
                        goto L1;
                    }

                    result[t + 32 * (2 + 2 * p + i)] = Warp.ActiveMask();
                }

                result[t + 192] = Warp.ActiveMask();
                result[t + 224] = (uint)p;
            }
        });
    }
}
