#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>Four ints that a kernel of <see cref="ManagedBlockContextKernels"/> keeps across a barrier.</summary>
[System.Runtime.CompilerServices.InlineArray(4)]
public struct BlockContextCells
{
    private int _element;
}

/// <summary>
/// A device function whose frame holds a private struct, so a kernel of another class keeps the frame as an object.
/// </summary>
[SkipSnapshotConsistency("Run by ManagedBlockContextTests")]
public static partial class ManagedBlockContextHiddenFrame
{
    private struct Hidden
    {
        public int Value;
    }

    [GpuDeviceFunction]
    public static int WaitThenRead(int[] values, int index, int seed)
    {
        Hidden hidden;
        hidden.Value = seed * 10;
        Gpu.SyncThreads();
        return values[index] + hidden.Value;
    }
}

/// <summary>
/// Kernels that show the state a block leaves in its thread contexts: the managed path runs the blocks one after the
/// other on the contexts of one block.
/// </summary>
[SkipSnapshotConsistency("Run by ManagedBlockContextTests")]
public static partial class ManagedBlockContextKernels
{
    // Fails after its barrier where the index is out of range or the divisor is 0, which leaves its frame at the barrier
    [GpuDeviceFunction]
    private static int WaitThenDivide(int[] values, int index, int divisor, int seed)
    {
        int kept = seed * 10;
        Gpu.SyncThreads();
        return values[index] / divisor + kept;
    }

    // The same for the unsafe kernels, whose callees keep unsafe frames as well: structs in the context of the kernel
    [GpuDeviceFunction]
    private static unsafe int WaitThenDivideUnsafe(int[] values, int index, int divisor, int seed)
    {
        int kept = seed * 10;
        Gpu.SyncThreads();
        return values[index] / divisor + kept;
    }

    [GpuKernel]
    public static void NestedCallKernel(int[] values, int[] indices, int[] divisors, int[] output)
    {
        int g = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int read = WaitThenDivide(values, indices[g], divisors[g], g + 1);
        output[g] = read + 1;
    }

    [GpuKernel]
    public static unsafe void NestedCallUnsafeKernel(int[] values, int[] indices, int[] divisors, int[] output)
    {
        int g = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int read = WaitThenDivideUnsafe(values, indices[g], divisors[g], g + 1);
        output[g] = read + 1;
    }

    // The frame is held as an object, which the callee creates on first use
    [GpuKernel]
    public static void HiddenFrameKernel(int[] values, int[] indices, int[] output)
    {
        int g = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int read = ManagedBlockContextHiddenFrame.WaitThenRead(values, indices[g], g + 1);
        output[g] = read + 1;
    }

    [GpuKernel]
    public static unsafe void HiddenFrameUnsafeKernel(int[] values, int[] indices, int[] output)
    {
        int g = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int read = ManagedBlockContextHiddenFrame.WaitThenRead(values, indices[g], g + 1);
        output[g] = read + 1;
    }

    // The address of a local that is kept across the barrier, in the thread's own context
    [GpuKernel]
    public static unsafe void AddressOfLocalKernel(int[] output)
    {
        int g = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int kept = g + 1;
        Gpu.SyncThreads();
        int* p = &kept;
        *p += 100;
        output[g] = kept;
    }

    // Storage that C# gives as zeros: a stackalloc span before the barrier and an inline array kept across it
    [GpuKernel]
    public static void ZeroedStorageKernel(int[] output)
    {
        int g = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        Span<int> scratch = stackalloc int[4];
        scratch[g & 3] += g + 1;
        BlockContextCells cells = default;
        cells[(g + 1) & 3] += scratch[0] + scratch[1] + scratch[2] + scratch[3];
        Gpu.SyncThreads();
        output[g] = cells[0] + cells[1] + cells[2] + cells[3];
    }

    [GpuDeviceFunction]
    private static int ExchangeSum(int value, uint mask) => value + Warp.ShuffleXorSync(mask, value, 2);

    [GpuDeviceFunction]
    private static unsafe int ExchangeSumUnsafe(int value, uint mask) => value + Warp.ShuffleXorSync(mask, value, 2);

    // The odd lanes of block 0 exit before its shuffles, so the lanes of the block visit them a different number of times
    [GpuKernel]
    public static void ShuffleAfterExitKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int g = BlockIndex.X * 32 + lane;
        if (BlockIndex.X == 0 && (lane & 1) != 0)
        {
            return;
        }

        uint mask = BlockIndex.X == 0 ? 0x55555555u : 0xFFFFFFFFu;
        int v = Warp.ShuffleXorSync(mask, g, 2);
        output[g] = ExchangeSum(v, mask);
    }

    [GpuKernel]
    public static unsafe void ShuffleAfterExitUnsafeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int g = BlockIndex.X * 32 + lane;
        if (BlockIndex.X == 0 && (lane & 1) != 0)
        {
            return;
        }

        uint mask = BlockIndex.X == 0 ? 0x55555555u : 0xFFFFFFFFu;
        int v = Warp.ShuffleXorSync(mask, g, 2);
        output[g] = ExchangeSumUnsafe(v, mask);
    }

    [GpuDeviceFunction]
    private static int PairSum(int value) => value + Warp.ShuffleXorSync(0xFFFFFFFFu, value, 1);

    [GpuDeviceFunction]
    private static unsafe int PairSumUnsafe(int value) => value + Warp.ShuffleXorSync(0xFFFFFFFFu, value, 1);

    // The halves of the warp call PairSum from two places in splitBlock (the lanes never meet, which CUDA leaves
    // undefined and the CPU paths report) and from one place in the other blocks
    [GpuKernel]
    public static void SplitWarpKernel(int[] output, int splitBlock)
    {
        int lane = ThreadIndex.X;
        int g = BlockIndex.X * 32 + lane;
        int sum;
        if (BlockIndex.X == splitBlock && lane >= 16)
        {
            sum = PairSum(g);
        }
        else
        {
            sum = PairSum(g);
        }

        output[g] = sum;
    }

    [GpuKernel]
    public static unsafe void SplitWarpUnsafeKernel(int[] output, int splitBlock)
    {
        int lane = ThreadIndex.X;
        int g = BlockIndex.X * 32 + lane;
        int sum;
        if (BlockIndex.X == splitBlock && lane >= 16)
        {
            sum = PairSumUnsafe(g);
        }
        else
        {
            sum = PairSumUnsafe(g);
        }

        output[g] = sum;
    }

    // Two shuffles of the full mask, one in each half of the warp: the first block ends the launch, whatever the grid is
    [GpuKernel]
    public static void StallKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int v = lane;
        output[lane] = 1;
        if (lane < 16)
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
        }
        else
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 2);
        }

        output[lane] = v + 2;
    }

    [GpuKernel]
    public static unsafe void StallUnsafeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int v = lane;
        output[lane] = 1;
        if (lane < 16)
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
        }
        else
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 2);
        }

        output[lane] = v + 2;
    }

    // One result per thread of the grid, whatever the contexts are
    [GpuKernel]
    public static int GridCoordinatesKernel(int scale)
    {
        int x = BlockIndex.X;
        Gpu.SyncThreads();
        return ((BlockIndex.Z * 10 + BlockIndex.Y) * 10 + x) * scale + ThreadIndex.X;
    }

    [GpuKernel(Cooperative = true)]
    public static void CooperativeKernel(int[] output)
    {
        output[0] = 1;
        Gpu.SyncGrid();
        output[0] = 2;
    }
}
