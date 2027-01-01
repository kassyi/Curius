#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>A struct argument that holds an array, for <see cref="ManagedRaceRangeKernels"/>.</summary>
public struct RaceRangeHolder
{
    public int[] Data;
    public int Offset;
}

/// <summary>A struct that a kernel writes through a field, for <see cref="ManagedRaceRangeKernels"/>.</summary>
public struct RaceCell
{
    public int Value;
}

/// <summary>A struct whose members wait for the block, for <see cref="ManagedRaceRangeKernels"/>.</summary>
public partial struct RaceWaitingBox
{
    public int V;

    public int WaitedOnSet
    {
        readonly get => V;

        [GpuDeviceFunction]
        set
        {
            Gpu.SyncThreads();
            V = value;
        }
    }

    public readonly int WaitedOnGet
    {
        [GpuDeviceFunction]
        get
        {
            Gpu.SyncThreads();
            return V;
        }
    }

    [GpuDeviceFunction]
    public static implicit operator int(RaceWaitingBox box)
    {
        Gpu.SyncThreads();
        return box.V;
    }

    [GpuDeviceFunction]
    public static bool operator true(RaceWaitingBox box)
    {
        Gpu.SyncThreads();
        return box.V != 0;
    }

    public static bool operator false(RaceWaitingBox box) => box.V == 0;
}

/// <summary>Kernels whose arguments of each kind are registered with the race detector when the grid starts.</summary>
[SkipSnapshotConsistency("Run by ManagedRaceRangeTests, which checks the ranges the managed path registers")]
public static partial class ManagedRaceRangeKernels
{
    // Every kind of argument that has memory: an array, a span, a reference, an array held by a struct, and the output
    [GpuKernel]
    public static void SumArgumentsKernel(int[] a, Span<int> s, ref int total, RaceRangeHolder h, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = a[t];
        Gpu.SyncThreads();
        output[t] += s[t] + total + h.Data[t] + h.Offset;
    }

    // A write whose value comes from a device function that reaches a barrier is reported after the barrier: a plain
    // target, a chained assignment, and a field of an array element
    [GpuKernel]
    public static void WaitingValueKernel(Span<int> s, Span<int> chained, Span<RaceCell> cells, int[] a)
    {
        int t = ThreadIndex.X;
        s[t] = WaitAndGet(a[t]);
        chained[t] = s[t] = WaitAndGet(a[t]);
        cells[t].Value = WaitAndGet(a[t]);
    }

    // Each thread reads the element of its neighbor, and then writes its own with a value that waits in a struct member:
    // the barrier in the member is all that orders the read and the write
    [GpuKernel]
    public static void WaitingMemberKernel(Span<int> set, Span<int> increment, Span<int> initializer, Span<int> with,
        Span<int> condition, int[] seen)
    {
        int t = ThreadIndex.X;
        int next = (t + 1) % BlockDimension.X;
        RaceWaitingBox box = default;
        box.V = t;
        seen[t] = set[next] + increment[next] + initializer[next] + with[next] + condition[next];
        set[t] = box.WaitedOnSet = t + 10;
        increment[t] = box.WaitedOnSet++;
        initializer[t] = new RaceWaitingBox { WaitedOnSet = t + 20 }.V;
        with[t] = (box with { WaitedOnSet = t + 30 }).V;
        condition[t] = box ? 40 : 50;
    }

    // As WaitingMemberKernel, with the value that waits inside parentheses and checked(...), which are no operations
    [GpuKernel]
    public static void WrappedWaitingMemberKernel(Span<int> get, Span<int> convert, Span<int> overflow, Span<int> set,
        int[] seen)
    {
        int t = ThreadIndex.X;
        int next = (t + 1) % BlockDimension.X;
        RaceWaitingBox box = default;
        box.V = t;
        seen[t] = get[next] + convert[next] + overflow[next] + set[next];
        get[t] = (box.WaitedOnGet);
        convert[t] = (box);
        overflow[t] = checked(box.WaitedOnGet + 1);
        set[t] = (box.WaitedOnSet = t + 10);
    }

    // As WaitingMemberKernel, in the body of an unrolled loop, which runs as a copy of the lambda
    [GpuKernel]
    public static void UnrolledWaitingMemberKernel(RaceCell[] get, RaceCell[] set, int[] seen)
    {
        int t = ThreadIndex.X;
        int next = (t + 1) % BlockDimension.X;
        RaceWaitingBox box = default;
        box.V = t;
        seen[t] = get[next].Value + set[next].Value;
        Gpu.ForUnroll(0, 1, i =>
        {
            get[t].Value = box.WaitedOnGet + i;
            set[t].Value = box.WaitedOnSet = t + 10 + i;
        });
    }

    // As WaitingMemberKernel, in a kernel that reads the active mask, whose body is lowered before it runs on stacks
    [GpuKernel]
    public static void MaskedWaitingMemberKernel(Span<int> get, Span<int> set, int[] seen)
    {
        int t = ThreadIndex.X;
        int next = (t + 1) % BlockDimension.X;
        RaceWaitingBox box = default;
        box.V = t;
        seen[t] = get[next] + set[next];
        int none = (int)(Warp.ActiveMask() & 0u);
        get[t] = box.WaitedOnGet + none;
        set[t] = box.WaitedOnSet = t + 10 + none;
    }

    [GpuDeviceFunction]
    private static int WaitAndGet(int value)
    {
        Gpu.SyncThreads();
        return value + 1;
    }

    // The families of the atomic reports that the unsigned and signed minimum and maximum make
    [GpuKernel]
    public static void MinMaxKernel(uint[] u, int[] i)
    {
        int t = ThreadIndex.X;
        Gpu.AtomicMin(ref u[0], (uint)t);
        Gpu.AtomicMax(ref u[1], (uint)t);
        Gpu.AtomicMin(ref i[0], t);
    }

    // A kernel that returns a value has an automatic result next to its arguments
    [GpuKernel]
    public static int ReturningKernel(int[] a, Span<int> s)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        return a[t] + s[t];
    }

    // The array of a ref parameter is registered like the array of a value parameter
    [GpuKernel]
    public static void RefArrayKernel(ref int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = a[t];
        Gpu.SyncThreads();
        output[t] += 1;
    }

    // An array argument that is null: the launch must not look at it unless the kernel does
    [GpuKernel]
    public static void NullArrayUnusedKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = t;
        Gpu.SyncThreads();
        output[t] += 1;
    }

    [GpuKernel]
    public static void NullArrayReadKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = a[t];
        Gpu.SyncThreads();
        output[t] += 1;
    }

    // Only a scalar and the output
    [GpuKernel]
    public static void ScalarKernel(int n, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = n + t;
        Gpu.SyncThreads();
        output[t] += 1;
    }

    // The same kernel with no barrier and with two: how many epochs the managed path starts depends on the barriers
    [GpuKernel]
    public static void NoBarrierKernel(int n, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = n + t;
    }

    [GpuKernel]
    public static void TwoBarrierKernel(int n, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = n + t;
        Gpu.SyncThreads();
        output[t] += 1;
        Gpu.SyncThreads();
        output[t] += 1;
    }

    // Blocks that meet at a grid barrier run in phases, which another launch path starts
    [GpuKernel(Cooperative = true)]
    public static void CooperativeKernel(int[] input, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = input[t] + 1;
        Gpu.SyncGrid();
        output[t] += 1;
    }
}
