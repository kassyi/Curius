using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

[SkipSnapshotConsistency("The iteration counters of a foreach over a device iterator are checked by EmissionShapeTests")]
public static partial class ActiveMaskIteratorKernels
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

    // The trip count of the iterator reads the thread index, so it is not the same for every lane
    [GpuDeviceFunction]
    public static IEnumerable<int> CountToLane()
    {
        for (int i = 0; i < (ThreadIndex.X & 3) + 1; i++)
        {
            yield return i;
        }
    }

    // A read after a continue in the body of the foreach: the foreach counts its elements and the read is keyed by it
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

    // A loop written in the body of the foreach is keyed by its own counter and by the counter of the foreach
    [GpuKernel]
    public static void IteratorLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldOnce())
        {
            int j = 0;
            while (j <= (t & 3))
            {
                result[t + 32 * j] = Warp.ActiveMask();
                j++;
            }
        }
    }

    // The body is emitted once for each yield of the iterator, and each copy increments the counter
    [GpuKernel]
    public static void IteratorTwoYieldsKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldTwice())
        {
            if ((t & 1) == 0)
            {
                continue;
            }

            result[t + 32 * k] = Warp.ActiveMask();
        }
    }

    // A foreach over an iterator that holds no read: no counter
    [GpuKernel]
    public static void IteratorWithoutReadKernel(int[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in CountTo(2))
        {
            result[t] += k;
        }
    }

    // A counted for loop in the body of the foreach: its copy renames the loop variable, so the loop is keyed by a counter
    // and not by the variable
    [GpuKernel]
    public static void IteratorForLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in YieldOnce())
        {
            for (int i = 0; i < 2; i++)
            {
                if ((t & 3) == i + 1)
                {
                    continue;
                }

                result[t + 32 * i] = Warp.ActiveMask();
            }
        }
    }

    // The lanes pass a different number of elements: an iterator that has no argument is still not uniform
    [GpuKernel]
    public static void IteratorLaneTripCountKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        foreach (var k in CountToLane())
        {
            result[t + 32 * k] = Warp.ActiveMask();
        }
    }
}
