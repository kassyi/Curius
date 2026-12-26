#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct with a field that a returned reference selects.</summary>
public struct StableReferencePair
{
    public int First;
    public int Second;
}

/// <summary>A window of an array whose members select an element by the fields alone.</summary>
public partial struct StableReferenceWindow
{
    public int[] Cells;
    public int Start { get; set; }

    public ref int First => ref Cells[Start];

    [GpuDeviceFunction]
    public ref int At(int i) => ref Cells[Start + i];
}

/// <summary>
/// Reference arguments that a call or a span of an array selects, and that name the same element whenever they are
/// evaluated, around a barrier: before a later argument that waits, and as an argument of a function that waits.
/// </summary>
public static partial class StableReferenceArgumentDifferentialKernels
{
    // The value depends on what another thread writes before the barrier
    [GpuDeviceFunction]
    public static int Exchange(int[] scratch, int i)
    {
        scratch[i] = i + 1;
        Gpu.SyncThreads();
        return scratch[(i + 1) % BlockDimension.X];
    }

    [GpuDeviceFunction]
    public static ref int Slot(int[] cells, int i) => ref cells[i];

    [GpuDeviceFunction]
    public static ref int SecondOf(StableReferencePair[] cells, int i)
    {
        return ref cells[i].Second;
    }

    [GpuDeviceFunction]
    public static void AddTo(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static int Sum(in int first, int second) => (first * 100) + second;

    [GpuDeviceFunction]
    public static int WriteThenExchange(int[] cells, int[] scratch, int i)
    {
        cells[i] = 7;
        return Exchange(scratch, i);
    }

    [GpuDeviceFunction]
    public static int WriteThenRead(in int value, int[] cells, int i)
    {
        cells[i] = 5;
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    public static void AddAfterBarrier(ref int target, int value)
    {
        target += value;
        Gpu.SyncThreads();
        target += value;
    }

    [GpuKernel]
    public static void CallBeforeASplitKernel(int[] scratch, int[] result)
    {
        int i = ThreadIndex.X;
        AddTo(ref Slot(result, i), Exchange(scratch, i));

        // The next call writes the elements that this one read in other threads
        Gpu.SyncThreads();
        Gpu.AtomicAdd(ref Slot(result, (i + 1) % BlockDimension.X), Exchange(scratch, i) * 100);
    }

    [GpuKernel]
    public static void SpanOfAnArrayBeforeASplitKernel(int[] scratch, int[] result)
    {
        int i = ThreadIndex.X;
        AddTo(ref result.AsSpan()[i], Exchange(scratch, i));
        Gpu.SyncThreads();
        Gpu.AtomicAdd(ref result.AsSpan(i)[0], Exchange(scratch, i) * 100);
    }

    [GpuKernel]
    public static void FieldOfACallBeforeASplitKernel(int[] scratch, StableReferencePair[] pairs, int[] result)
    {
        int i = ThreadIndex.X;
        AddTo(ref SecondOf(pairs, i), Exchange(scratch, i));
        result[i] = pairs[i].Second;
    }

    // The in argument is read by the callee, after the later argument wrote the element
    [GpuKernel]
    public static void InCallBeforeAWriteKernel(int[] scratch, int[] cells, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Sum(in Slot(cells, i), WriteThenExchange(cells, scratch, i));
    }

    [GpuKernel]
    public static void ArgumentOfAWaitingCallKernel(int[] cells, int[] result)
    {
        int i = ThreadIndex.X;
        int read = WriteThenRead(cells.AsSpan()[i], cells, i);
        read = (read * 10) + WriteThenRead(in Slot(cells, i), cells, i);
        AddAfterBarrier(ref Slot(result, i), i);
        Gpu.AtomicAdd(ref result[i], read * 1000);
    }

    [GpuDeviceFunction]
    public static int Half(int i) => i / 2;

    [GpuDeviceFunction]
    public static ref int GuardedSlot(int[] cells, int i)
    {
        if (i > 1000)
        {
            return ref cells[0];
        }

        int k = Half(i * 2);
        return ref Slot(cells, k);
    }

    [GpuDeviceFunction]
    public static ref int CountedSlot(Span<int> cells, int i)
    {
        int k = 0;
        for (int j = 0; j < i; j++)
        {
            k++;
        }

        ref int cell = ref cells.Slice(k)[0];
        return ref cell;
    }

    [GpuDeviceFunction]
    public static ref int Same(ref int cell) => ref cell;

    // The bodies hold statements, and other calls that the arguments determine
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BodyOfStatementsKernel(int[] scratch, int[] cells, int[] result)
    {
        int i = ThreadIndex.X;
        AddTo(ref GuardedSlot(result, i), Exchange(scratch, i));
        Gpu.SyncThreads();
        AddTo(ref CountedSlot(cells, i), Exchange(scratch, i));
        AddTo(ref Same(ref result[i]), cells[i] * 100);
        AddAfterBarrier(ref GuardedSlot(result, i), 10_000);
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void MemberOfAStructKernel(int[] scratch, int[] result)
    {
        int i = ThreadIndex.X;
        var window = new StableReferenceWindow { Cells = result, Start = i };
        AddTo(ref window.First, Exchange(scratch, i));
        Gpu.SyncThreads();
        AddTo(ref window.At(0), Exchange(scratch, i) * 100);
        AddAfterBarrier(ref window.First, 10_000);
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConditionalBetweenCallsKernel(int[] scratch, int[] result)
    {
        int i = ThreadIndex.X;
        AddTo(ref (i > 3 ? ref Slot(result, i) : ref GuardedSlot(result, i)), Exchange(scratch, i));
        AddAfterBarrier(ref (i > 3 ? ref Slot(result, i) : ref result[i]), 10_000);
    }

    [GpuDeviceFunction]
    public static int ClearThenExchange(int[] index, int[] scratch, int i)
    {
        int next = Exchange(scratch, i);
        index[i] = 0;
        Gpu.SyncThreads();
        return next;
    }

    [GpuDeviceFunction]
    public static ref int SpanSlot(Span<int> cells, int i) => ref cells[i];

    [GpuDeviceFunction]
    public static void AddBoth(ref int target, int first, int second) => target += (first * 10_000) + second;

    // What the call that waits writes selects nothing: the index is read before it
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void IndexFromMemoryKernel(int[] scratch, int[] index, int[] result, int form)
    {
        int i = ThreadIndex.X;
        index[i] = i;
        Gpu.SyncThreads();
        if (form == 0)
        {
            AddTo(ref Slot(result, index[i]), ClearThenExchange(index, scratch, i));
        }
        else if (form == 1)
        {
            AddTo(ref Same(ref Slot(result, index[i])), ClearThenExchange(index, scratch, i));
        }
        else if (form == 2)
        {
            AddTo(ref result.AsSpan().Slice(index[i])[0], ClearThenExchange(index, scratch, i));
        }
        else if (form == 3)
        {
            AddTo(ref SpanSlot(result.AsSpan(index[i]), 0), ClearThenExchange(index, scratch, i));
        }
        else if (form == 4)
        {
            AddTo(ref (index[i] == i ? ref Slot(result, i) : ref scratch[i]), ClearThenExchange(index, scratch, i));
        }
        else
        {
            var windows = new StableReferenceWindow { Cells = result, Start = 0 };
            AddTo(ref windows.At(index[i]), ClearThenExchange(index, scratch, i));
        }
    }

    // The variables that select the element are written before the split ends
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void IndexWrittenLaterKernel(int[] scratch, int[] result, int form)
    {
        int i = ThreadIndex.X;
        int k = i;
        if (form == 0)
        {
            AddTo(ref Slot(result, k), (k = 0) + Exchange(scratch, i));
        }
        else if (form == 1)
        {
            AddTo(ref Slot(result, k++), Exchange(scratch, k - 1));
        }
        else
        {
            var window = new StableReferenceWindow { Cells = result, Start = i };
            AddTo(ref window.First, (window.Start = 0) + Exchange(scratch, i));
        }
    }

    // The other argument is read before the split as well
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ArgumentBesideAReferenceKernel(int[] scratch, int[] index, int[] result)
    {
        int i = ThreadIndex.X;
        index[i] = i;
        Gpu.SyncThreads();
        AddBoth(ref Slot(result, i), index[i], ClearThenExchange(index, scratch, i));
    }

    [GpuDeviceFunction]
    public static int ReadAfterBarrier(in int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    // Another thread writes the element before the barrier. Selecting it reads nothing, so there is no data race
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LocationWrittenByAnotherThreadKernel(int[] scratch, int[] result, int form)
    {
        int i = ThreadIndex.X;
        result[(i + 1) % BlockDimension.X] = 100;
        if (form == 0)
        {
            AddTo(ref result[i], Exchange(scratch, i));
        }
        else if (form == 1)
        {
            AddTo(ref result.AsSpan()[i], Exchange(scratch, i));
        }
        else if (form == 2)
        {
            AddTo(ref (i >= 0 ? ref result[i] : ref scratch[i]), Exchange(scratch, i));
        }
        else
        {
            int read = ReadAfterBarrier(in result.AsSpan()[i]);
            Gpu.SyncThreads();
            result[i] = read + Exchange(scratch, i);
        }
    }
}
