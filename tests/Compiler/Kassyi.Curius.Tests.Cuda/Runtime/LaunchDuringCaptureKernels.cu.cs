using System;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.Cuda.Runtime;

/// <summary>A struct argument that holds an array, which a launcher copies into a device region of its own.</summary>
public struct LaunchDuringCaptureHolder
{
    public int[] Items;
}

/// <summary>
/// The kernels of <see cref="LaunchDuringCaptureTests"/>, one for each reason why a launcher calls a driver function
/// that a capture forbids: an array, a value passed by reference, a struct that holds an array, nothing but the wait, a
/// returned value and the scratch of <c>AsParallel()</c>; and one whose argument runs code of the caller.
/// </summary>
[SkipSnapshotConsistency]
public static partial class LaunchDuringCaptureKernels
{
    [GpuKernel]
    public static void AddOneKernel(int[] data)
    {
        data[ThreadIndex.X] += 1;
    }

    [GpuKernel]
    public static void AddOneToMemoryKernel(Memory<int> data)
    {
        data.Span[ThreadIndex.X] += 1;
    }

    [GpuKernel]
    public static void AddToTotalKernel(int value, ref int total, out int copy)
    {
        total += value;
        copy = value;
    }

    [GpuKernel]
    public static void AddOneToHeldKernel(LaunchDuringCaptureHolder holder)
    {
        holder.Items[ThreadIndex.X] += 1;
    }

    [GpuKernel]
    public static void AddToHeldKernel(LaunchDuringCaptureHolder holder, in int value)
    {
        holder.Items[ThreadIndex.X] += value;
    }

    // Its epoch on a captured stream adds a node to the graph
    [GpuKernel(Cooperative = true)]
    public static void AddToHeldAndSyncKernel(LaunchDuringCaptureHolder holder, in int value)
    {
        holder.Items[ThreadIndex.X] += value;
        Gpu.SyncGrid();
    }

    // An in argument that overlaps nothing goes by value
    [GpuKernel]
    public static void AddInToArrayKernel(int[] data, in int value)
    {
        if (ThreadIndex.X < data.Length)
        {
            data[ThreadIndex.X] += value;
        }
    }

    // Takes no memory: its launcher allocates nothing and still waits for the launch
    [GpuKernel]
    public static void ScalarOnlyKernel(int value)
    {
        int twice = value * 2;
    }

    [GpuKernel]
    public static int TwiceKernel(int value)
    {
        return value * 2;
    }

    [GpuKernel(Cooperative = true)]
    public static void ParallelSumKernel(int[] data, int[] sums)
    {
        int sum = data.AsStackEnumerable().AsParallel().Sum();
        sums[BlockIndex.X * BlockDimension.X + ThreadIndex.X] = sum;
    }
}
