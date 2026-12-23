using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedSpanWrite;

public struct SliceStart
{
    public int Start;
}

public ref struct SpanHolder
{
    public Span<int> Span;
}

// No kernel here is reported: each thread writes its own elements, only one thread writes, the span is not shared, or
// the analysis cannot tell.
[SkipSnapshotConsistency("Analyzer case")]
public static partial class SharedSpanWriteSafe
{
    [GpuKernel]
    public static void ThreadSliceKernel(int[] data)
    {
        data.AsSpan(ThreadIndex.X * 8, 8).Sort();
    }

    [GpuKernel]
    public static void FirstThreadBranchKernel(int[] data)
    {
        if (ThreadIndex.X == 0)
        {
            data.AsSpan().Sort();
        }
    }

    [GpuKernel]
    public static void SingleThreadBodyKernel(int[] data)
    {
        Gpu.SingleThread(() => data.AsSpan().Sort());
    }

    [GpuKernel]
    public static void StackSpanKernel(int[] data)
    {
        Span<int> local = stackalloc int[8];
        local.Sort();
        local.Fill(1);
    }

    [GpuKernel]
    public static void CopyToStackKernel(int[] data)
    {
        Span<int> local = stackalloc int[8];
        data.AsSpan(0, 8).CopyTo(local);
    }

    [GpuKernel]
    public static void TwoParametersKernel(int[] first, int[] second, bool useFirst)
    {
        var span = useFirst ? first.AsSpan() : second.AsSpan();
        span.Sort();
    }

    [GpuKernel]
    public static void LocalOffsetKernel(int[] data)
    {
        var offset = ThreadIndex.X * 8;
        data.AsSpan(offset, 8).Sort();
    }

    [GpuKernel]
    public static void SliceReassignedPerThreadKernel(int[] data)
    {
        var rest = data.AsSpan();
        for (var i = 0; i < 4; i++)
        {
            rest = rest.Slice(ThreadIndex.X + 1);
        }

        rest.Fill(0);
    }

    [GpuKernel]
    public static void ConvertedThreadIndexKernel(int[] data)
    {
        data.AsSpan((int)(long)ThreadIndex.X * 8, 8).Sort();
    }

    [GpuKernel]
    public static void StructFieldKernel(int[] data)
    {
        SliceStart slice = default;
        slice.Start = ThreadIndex.X * 8;
        data.AsSpan(slice.Start, 8).Sort();
    }

    [GpuKernel]
    public static void SwitchOnThreadKernel(int[] data)
    {
        switch (ThreadIndex.X)
        {
            case 0:
                data.AsSpan().Sort();
                break;
            default:
                break;
        }
    }

    [GpuKernel]
    public static void EarlyReturnKernel(int[] data)
    {
        if (ThreadIndex.X != 0)
        {
            return;
        }

        data.AsSpan().Sort();
    }

    [GpuKernel]
    public static void WarpLengthKernel(int[] data)
    {
        data.AsSpan(0, Gpu.WarpId() + 1).Fill(0);
    }

    [GpuKernel]
    public static void GridStrideKernel(int[] data, int count)
    {
        Gpu.GridStrideLoop(count, i => data.AsSpan(i, 1).Fill(0));
    }

    [GpuKernel]
    public static void ForUnrollThreadKernel(int[] data)
    {
        Gpu.ForUnroll(0, 4, k => data.AsSpan(ThreadIndex.X * 4 + k, 1).Fill(0));
    }

    [GpuKernel]
    public static void ReadOnlyViewKernel(int[] data, int[] result)
    {
        ReadOnlySpan<int> view = data;
        view.Slice(1).CopyTo(result.AsSpan(ThreadIndex.X, 1));
    }

    [GpuKernel]
    public static void ReassignedToUnknownKernel(int[] data)
    {
        data = Pick(data);
        data.AsSpan().Sort();
    }

    [GpuKernel]
    public static void UnknownCallKernel(int[] data)
    {
        var span = Pick(data).AsSpan();
        span.Sort();
    }

    [GpuKernel]
    public static void ThreadDependentLoopKernel(int[] data)
    {
        for (var i = 0; i < ThreadIndex.X; i++)
        {
            data.AsSpan(0, 4).Fill(i);
        }
    }

    [GpuKernel]
    public static void ThreadChoosesSliceKernel(int[] data)
    {
        var span = ThreadIndex.X == 0 ? data.AsSpan(0, 4) : data.AsSpan(4, 4);
        span.Sort();
    }

    [GpuKernel]
    public static void ThreadOffsetThroughLoopKernel(int[] data)
    {
        var start = 0;
        for (var i = 0; i < 4; i++)
        {
            start += ThreadIndex.X;
        }

        data.AsSpan(start, 4).Sort();
    }

    [GpuKernel]
    public static void ThreadSwitchExpressionKernel(int[] data)
    {
        var span = ThreadIndex.X switch { 0 => data.AsSpan(0, 4), _ => data.AsSpan(4, 4) };
        span.Fill(0);
    }

    [GpuKernel]
    public static void OutArgumentKernel(int[] data)
    {
        Replace(out data);
        data.AsSpan().Sort();
    }

    [GpuKernel]
    public static void RefArgumentKernel(int[] data)
    {
        Swap(ref data);
        data.AsSpan().Sort();
    }

    [GpuKernel]
    public static void ArrayFillOwnRangeKernel(int[] data)
    {
        Array.Fill(data, 1, ThreadIndex.X * 4, 4);
    }

    [GpuKernel]
    public static void ArrayClearOwnRangeKernel(int[] data)
    {
        Array.Clear(data, ThreadIndex.X * 4, 4);
    }

    [GpuKernel]
    public static void ArrayReverseOwnRangeKernel(int[] data)
    {
        Array.Reverse(data, ThreadIndex.X * 4, 4);
    }

    [GpuKernel]
    public static void ArrayCopyOwnRangeKernel(int[] source, int[] target)
    {
        Array.Copy(source, 0, target, ThreadIndex.X * 4, 4);
    }

    [GpuKernel]
    public static void ArrayCopyOwnLengthKernel(int[] source, int[] target)
    {
        Array.Copy(source, target, ThreadIndex.X);
    }

    [GpuKernel]
    public static void ArrayClearNamedOwnRangeKernel(int[] data)
    {
        Array.Clear(length: 4, index: ThreadIndex.X * 4, array: data);
    }

    // The start is written through a ref local, so each thread has its own slice
    [GpuKernel]
    public static void SliceStartWrittenThroughRefLocalKernel(int[] data)
    {
        int start = 0;
        ref int alias = ref start;
        alias = ThreadIndex.X * 4;
        data.AsSpan(start, 4).Fill(1);
    }

    // The threads copy different numbers of elements
    [GpuKernel]
    public static void CopyOwnLengthKernel(int[] source, int[] target)
    {
        source.AsSpan(0, ThreadIndex.X).CopyTo(target);
        source.AsSpan().Slice(ThreadIndex.X).CopyTo(target);
        source.AsSpan(0, ThreadIndex.X).TryCopyTo(target);
    }

    [GpuKernel]
    public static void CopyOwnLengthThroughLocalKernel(int[] source, int[] target)
    {
        var own = source.AsSpan(0, ThreadIndex.X);
        own.CopyTo(target);
    }

    // Which of the two slices the variable holds depends on the thread
    [GpuKernel]
    public static void AssignedPerThreadKernel(int[] data)
    {
        Span<int> span;
        if (ThreadIndex.X == 0)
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
    public static void SlicedInThreadDependentLoopKernel(int[] data)
    {
        var rest = data.AsSpan();
        for (var i = 0; i < ThreadIndex.X; i++)
        {
            rest = rest.Slice(1);
        }

        rest.Fill(0);
    }

    [GpuKernel]
    public static void ParameterReassignedPerThreadKernel(int[] first, Span<int> span)
    {
        if (ThreadIndex.X == 0)
        {
            span = span.Slice(4);
        }

        span.Clear();
    }

    // One assignment, but the thread decides in which turn of the loop it ran last
    [GpuKernel]
    public static void AssignedInThreadDependentLoopKernel(int[] data)
    {
        var i = 0;
        Span<int> span;
        do
        {
            span = data.AsSpan(i * 4, 4);
            i++;
        }
        while (i <= ThreadIndex.X);

        span.Fill(1);
    }

    // The parameter itself is moved, and no variable is given its value
    [GpuKernel]
    public static unsafe void MovedPointerParameterKernel(int* data)
    {
        for (var i = 0; i < ThreadIndex.X * 4; i++)
        {
            data++;
        }

        new Span<int>(data, 4).Fill(1);
    }

    [GpuKernel]
    public static void ArrayFillOwnLengthKernel(int[] data)
    {
        Array.Fill(data, 1, 0, ThreadIndex.X);
    }

    [GpuKernel]
    public static void ArrayClearOwnLengthKernel(int[] data)
    {
        Array.Clear(data, 0, ThreadIndex.X);
    }

    [GpuKernel]
    public static void ArrayReverseOwnLengthKernel(int[] data)
    {
        Array.Reverse(data, 0, ThreadIndex.X);
    }

    [GpuKernel]
    public static void ArrayCopyRangeOwnLengthKernel(int[] source, int[] target)
    {
        Array.Copy(source, 0, target, 0, ThreadIndex.X);
    }

    // The copy of the struct holds one of two slices, and the thread decides which
    [GpuKernel]
    public static void CopiedHolderKernel(int[] data)
    {
        SpanHolder holder = default;
        holder.Span = data.AsSpan(0, 4);
        if (ThreadIndex.X == 0)
        {
            holder.Span = data.AsSpan(4, 4);
        }

        var copy = holder;
        copy.Span.Fill(1);
    }

    [GpuKernel]
    public static void NamedOwnCreationKernel(int[] data)
    {
        new Span<int>(start: ThreadIndex.X * 4, length: 4, array: data).Fill(0);
    }

    private static int[] Pick(int[] source) => source;

    private static void Replace(out int[] array) => array = new int[4];

    private static void Swap(ref int[] array) => array = new int[4];
}
