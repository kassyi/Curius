#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.TestCases.Emission;

public struct ScratchLaunchPoint
{
    public int X;
    public int Y;
}

[SkipSnapshotConsistency("Launchers with a grid scratch checked line by line by EmissionShapeTests")]
public static partial class ScratchLaunchShapeKernels
{
    [GpuDeviceFunction]
    public static int Depth(int n) => n == 0 ? 0 : 1 + Depth(n - 1);

    [GpuKernel(Cooperative = true)]
    public static void PlainKernel(int[] data, int[] sums)
    {
        sums[BlockIndex.X] = data.AsStackEnumerable().AsParallel().Sum();
    }

    // One parameter of each kind that a pointer launcher is done with before the launch
    [GpuKernel(Cooperative = true)]
    public static void KindsKernel(int[] data, int value, ScratchLaunchPoint point, Memory<int>? extra, ref int total)
    {
        int sum = data.AsStackEnumerable().AsParallel().Sum();
        if (BlockIndex.X == 0 && ThreadIndex.X == 0)
        {
            total = sum + value + point.X + (extra.HasValue ? 1 : 0);
        }
    }

    [GpuKernel(Cooperative = true)]
    public static int ResultKernel(int[] data)
    {
        return data.AsStackEnumerable().AsParallel().Sum();
    }

    [GpuKernel(Cooperative = true)]
    public static void SlotKernel(int[] data, ref int[] sums)
    {
        int sum = data.AsStackEnumerable().AsParallel().Sum();
        sums = data;
        sums[BlockIndex.X] = sum;
    }

    [GpuKernel(Cooperative = true)]
    public static void RecursiveKernel(int[] data, int[] sums)
    {
        int sum = data.AsStackEnumerable().AsParallel().Sum();
        sums[BlockIndex.X] = sum + Depth(3);
    }

    // Cooperative without an aggregate: no scratch
    [GpuKernel(Cooperative = true)]
    public static void NoScratchKernel(int[] sums)
    {
        sums[BlockIndex.X] = 1;
    }
}
