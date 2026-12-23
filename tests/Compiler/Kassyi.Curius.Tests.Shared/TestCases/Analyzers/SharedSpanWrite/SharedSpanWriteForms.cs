using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedSpanWrite;

// Every kernel here is reported at its call: all the threads of a block that reach the call write the same elements of
// a span that is shared by the whole block. A call that writes two operands (Array.Sort(keys, items)) is reported once.
[SkipSnapshotConsistency("Analyzer case")]
public static partial class SharedSpanWriteForms
{
    [GpuKernel]
    public static void SortKernel(int[] data)
    {
        data.AsSpan().Sort();
    }

    [GpuKernel]
    public static void ReverseKernel(Span<int> data)
    {
        data.Reverse();
    }

    [GpuKernel]
    public static void FillKernel(int[] data)
    {
        data.AsSpan().Fill(1);
    }

    [GpuKernel]
    public static void ClearKernel(int[] data)
    {
        data.AsSpan(0, 8).Clear();
    }

    [GpuKernel]
    public static void CopyToTargetKernel(int[] source, int[] target)
    {
        source.AsSpan(0, 8).CopyTo(target);
    }

    [GpuKernel]
    public static void ArraySortKernel(int[] data)
    {
        Array.Sort(data);
    }

    [GpuKernel]
    public static void ArrayReverseKernel(int[] data)
    {
        Array.Reverse(data);
    }

    [GpuKernel]
    public static void ArrayCopyKernel(int[] source, int[] target)
    {
        Array.Copy(source, target, 8);
    }

    [GpuKernel]
    public static void ArrayFillKernel(int[] data)
    {
        Array.Fill(data, 7);
    }

    [GpuKernel]
    public static void ArraySortKeysAndItemsKernel(int[] keys, int[] items)
    {
        Array.Sort(keys, items);
    }

    [GpuKernel]
    public static void AliasKernel(int[] data)
    {
        var whole = data.AsSpan();
        var tail = whole.Slice(1);
        tail.Fill(3);
    }

    [GpuKernel]
    public static void BlockSliceKernel(int[] data)
    {
        data.AsSpan(BlockIndex.X * 8, 8).Sort();
    }

    [GpuKernel]
    public static void SpanConstructorKernel(int[] data)
    {
        new Span<int>(data, 4, 8).Fill(0);
    }

    [GpuKernel]
    public static void LoopCounterKernel(int[] data)
    {
        for (var i = 0; i < 4; i++)
        {
            data.AsSpan(i, 1).Fill(0);
        }
    }

    [GpuKernel]
    public static void SliceReassignedKernel(int[] data)
    {
        var rest = data.AsSpan();
        for (var i = 0; i < 4; i++)
        {
            rest = rest.Slice(1);
        }

        rest.Fill(0);
    }

    [GpuKernel]
    public static void BlockDimensionLengthKernel(int[] data)
    {
        data.AsSpan(0, BlockDimension.X).Fill(0);
    }

    [GpuKernel]
    public static void BlockWideBranchKernel(int[] data)
    {
        if (BlockIndex.X == 0)
        {
            data.AsSpan().Sort();
        }
    }

    [GpuKernel]
    public static void ConditionalSameRootKernel(int[] data, bool first)
    {
        var span = first ? data.AsSpan(0, 4) : data.AsSpan(4, 4);
        span.Sort();
    }

    [GpuKernel]
    public static void StructFieldRootKernel(SharedSpanArgs args)
    {
        args.Data.AsSpan().Sort();
    }

    [GpuKernel]
    public static unsafe void PointerRootKernel(int* data)
    {
        new Span<int>(data, 8).Fill(0);
    }

    [GpuKernel]
    public static void ArrayFillRangeKernel(int[] data)
    {
        Array.Fill(data, ThreadIndex.X, BlockIndex.X * 4, 4);
    }

    [GpuKernel]
    public static void ArrayClearRangeKernel(int[] data, int start)
    {
        Array.Clear(data, start, 4);
    }

    [GpuKernel]
    public static void ArrayReverseRangeKernel(int[] data)
    {
        Array.Reverse(data, 0, 4);
    }

    [GpuKernel]
    public static void ArrayCopyFromOwnSourceKernel(int[] source, int[] target)
    {
        Array.Copy(source, ThreadIndex.X * 4, target, 0, 4);
    }

    [GpuKernel]
    public static void ArrayCopyNamedArgumentsKernel(int[] source, int[] target)
    {
        Array.Copy(destinationArray: target, length: 8, sourceArray: source);
    }

    [GpuKernel]
    public static void ArrayFillExplicitTypeArgumentKernel(int[] data)
    {
        Array.Fill<int>(data, 7);
    }

    [GpuKernel]
    public static void SortExplicitTypeArgumentKernel(int[] data)
    {
        data.AsSpan().Sort<int>();
    }

    // The slices of the threads start at different elements and are equally long, so all of them write the same target
    [GpuKernel]
    public static void CopyFromOwnSliceKernel(int[] source, int[] target)
    {
        source.AsSpan(ThreadIndex.X * 4, 4).CopyTo(target);
    }

    [GpuKernel]
    public static void CopyTailKernel(int[] source, int[] target)
    {
        source.AsSpan().Slice(1).CopyTo(target);
    }

    [GpuKernel]
    public static void BlockWideAssignmentKernel(int[] data)
    {
        Span<int> span;
        if (BlockIndex.X == 0)
        {
            span = data.AsSpan(0, 4);
        }
        else
        {
            span = data.AsSpan(4, 4);
        }

        span.Clear();
    }

    [GpuKernel]
    public static void BlockWideLoopKernel(int[] data, int count)
    {
        var i = 0;
        Span<int> span;
        do
        {
            span = data.AsSpan(i * 4, 4);
            i++;
        }
        while (i <= count);

        span.Fill(1);
    }

    [GpuKernel]
    public static unsafe void BlockWideMovedPointerKernel(int* data, int count)
    {
        for (var i = 0; i < count; i++)
        {
            data++;
        }

        new Span<int>(data, 4).Fill(1);
    }

    [GpuKernel]
    public static void NamedCreationKernel(int[] data)
    {
        new Span<int>(start: 0, length: 8, array: data).Fill(0);
    }
}

public struct SharedSpanArgs
{
    public int[] Data;
}
