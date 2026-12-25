using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures;

[InlineArray(3)]
public struct ForeachCells
{
    private int _element;
}

/// <summary>A struct with the default layout, whose inline array is aligned.</summary>
public partial struct ForeachBlock
{
    public int Tag;
    public ForeachCells Cells;

    [GpuDeviceFunction]
    public int AddToEach(int amount)
    {
        int digits = 0;
        foreach (ref int cell in Cells)
        {
            cell += amount;
            digits = digits * 100 + cell;
        }

        return digits;
    }

    [GpuDeviceFunction]
    public int AddToEachOfThis(int amount)
    {
        int digits = 0;
        foreach (ref int cell in this.Cells)
        {
            cell += amount;
            digits = digits * 100 + cell;
        }

        return digits;
    }
}

/// <summary>
/// <c>foreach (ref ...)</c> over an inline array that is reached in each of the ways that name a location: the loop
/// variable refers to the elements where they lie. Every kernel adds <c>k + 1</c> to the elements of block <c>k</c>, or
/// reads them with <c>k + 1</c> added where the variable is <c>ref readonly</c>.
/// </summary>
[SkipSnapshotConsistency("Verified by InlineArrayRefForeachTests on the managed, native and CUDA paths")]
public static partial class InlineArrayRefForeachKernels
{
    [GpuDeviceFunction]
    private static int CountedIndex(ref int calls, int index)
    {
        calls++;
        return index;
    }

    [GpuKernel]
    public static void ArrayElementKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        int calls = 0;
        int digits = 0;
        foreach (ref int cell in blocks[CountedIndex(ref calls, k)].Cells)
        {
            cell += k + 1;
            digits = digits * 100 + cell;
        }

        output[k] = calls == 1 ? digits : -calls;
    }

    [GpuKernel]
    public static void RefLocalKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        ref ForeachBlock block = ref blocks[k];
        int digits = 0;
        foreach (ref int cell in block.Cells)
        {
            cell += k + 1;
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }

    [GpuKernel]
    public static void SpanElementKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        Span<ForeachBlock> view = blocks;
        int digits = 0;
        foreach (ref int cell in view[k].Cells)
        {
            cell += k + 1;
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }

    [GpuKernel]
    public static unsafe void PointerKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        fixed (ForeachBlock* start = blocks)
        {
            ForeachBlock* block = start + k;
            int digits = 0;
            foreach (ref int cell in block->Cells)
            {
                cell += k + 1;
                digits = digits * 100 + cell;
            }

            output[k] = digits;
        }
    }

    [GpuDeviceFunction]
    private static int AddToEach(ref ForeachBlock block, int amount)
    {
        int digits = 0;
        foreach (ref int cell in block.Cells)
        {
            cell += amount;
            digits = digits * 100 + cell;
        }

        return digits;
    }

    [GpuKernel]
    public static void RefParameterKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        output[k] = AddToEach(ref blocks[k], k + 1);
    }

    [GpuKernel]
    public static void OwnFieldKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        output[k] = blocks[k].AddToEach(k + 1);
    }

    [GpuKernel]
    public static void ArrayElementReadOnlyKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        int digits = 0;
        foreach (ref readonly int cell in blocks[k].Cells)
        {
            digits = digits * 100 + cell + k + 1;
        }

        output[k] = digits;
    }

    [GpuKernel]
    public static void ReadOnlyRefLocalKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        ref readonly ForeachBlock block = ref blocks[k];
        int digits = 0;
        foreach (ref readonly int cell in block.Cells)
        {
            digits = digits * 100 + cell + k + 1;
        }

        output[k] = digits;
    }

    [GpuKernel]
    public static void RefLocalOfCellsKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        ref ForeachCells cells = ref blocks[k].Cells;
        int digits = 0;
        foreach (ref int cell in cells)
        {
            cell += k + 1;
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }

    [GpuKernel]
    public static void ReadOnlySpanElementKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        ReadOnlySpan<ForeachBlock> view = blocks;
        int digits = 0;
        foreach (ref readonly int cell in view[k].Cells)
        {
            digits = digits * 100 + cell + k + 1;
        }

        output[k] = digits;
    }

    [GpuKernel]
    public static unsafe void PointerIndirectionKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        fixed (ForeachBlock* start = blocks)
        {
            ForeachBlock* block = start + k;
            int digits = 0;
            foreach (ref int cell in (*block).Cells)
            {
                cell += k + 1;
                digits = digits * 100 + cell;
            }

            output[k] = digits;
        }
    }

    [GpuKernel]
    public static unsafe void PointerElementKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        fixed (ForeachBlock* start = blocks)
        {
            int digits = 0;
            foreach (ref int cell in start[k].Cells)
            {
                cell += k + 1;
                digits = digits * 100 + cell;
            }

            output[k] = digits;
        }
    }

    [GpuDeviceFunction]
    private static int SumDigits(in ForeachBlock block, int amount)
    {
        int digits = 0;
        foreach (ref readonly int cell in block.Cells)
        {
            digits = digits * 100 + cell + amount;
        }

        return digits;
    }

    [GpuKernel]
    public static void InParameterKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        output[k] = SumDigits(in blocks[k], k + 1);
    }

    [GpuKernel]
    public static void FieldOfThisKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        output[k] = blocks[k].AddToEachOfThis(k + 1);
    }

    [GpuKernel]
    public static void LocalFunctionKernel(ForeachBlock[] blocks, int[] output)
    {
        static int Add(ref ForeachBlock block, int amount)
        {
            int digits = 0;
            foreach (ref int cell in block.Cells)
            {
                cell += amount;
                digits = digits * 100 + cell;
            }

            return digits;
        }

        int k = ThreadIndex.X;
        output[k] = Add(ref blocks[k], k + 1);
    }

    // The loops before and after the barrier: a thread reads the elements that its neighbor wrote
    [GpuKernel]
    public static void BarrierBetweenLoopsKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        foreach (ref int cell in blocks[k].Cells)
        {
            cell += k + 1;
        }

        Gpu.SyncThreads();
        int digits = 0;
        foreach (ref readonly int cell in blocks[(k + 1) % 4].Cells)
        {
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    // A barrier in the loop, which only a stack keeps (CURI0039 on the state machine)
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void BarrierInLoopKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        int digits = 0;
        foreach (ref int cell in blocks[k].Cells)
        {
            cell += k + 1;
            Gpu.SyncThreads();
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }

    // Each turn reads an element of the neighbor after the barrier that follows the neighbor's write
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void ReadOnlyBarrierInLoopKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        int digits = 0;
        int i = 0;
        foreach (ref readonly int cell in blocks[(k + 1) % 4].Cells)
        {
            blocks[k].Cells[i++] += k + 1;
            Gpu.SyncThreads();
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }
#endif
}
