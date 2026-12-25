#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct that holds an array, whose element a function selects through an index in memory.</summary>
public struct HeldReferenceCells
{
    public int[] Values;
}

/// <summary>A ref struct of numbers whose constructor reads an index in memory: the frame keeps the value itself.</summary>
public ref struct HeldReferenceView
{
    public int Seen;
    public int Value;

    public HeldReferenceView(int[] index, int i)
    {
        Seen = index[i];
        Value = 0;
    }
}

/// <summary>A ref struct that holds a span, whose element is an argument by reference.</summary>
public ref struct HeldReferenceSpan
{
    public Span<int> Cells;
}

/// <summary>
/// Reference arguments whose selection reads memory that another call changes before the split ends: the state machine
/// selects the element once and keeps its address in the frame.
/// </summary>
public static partial class HeldReferenceArgumentDifferentialKernels
{
    // The value depends on what another thread writes before the barrier
    [GpuDeviceFunction]
    public static int Exchange(int[] scratch, int i)
    {
        scratch[i] = i + 1;
        Gpu.SyncThreads();
        return scratch[(i + 1) % BlockDimension.X];
    }

    // A selection that runs after this call names the element of the next thread
    [GpuDeviceFunction]
    public static int MoveThenExchange(int[] index, int[] scratch, int i)
    {
        int next = Exchange(scratch, i);
        index[i] = (i + 1) % BlockDimension.X;
        Gpu.SyncThreads();
        return next;
    }

    [GpuDeviceFunction]
    public static ref int Indirect(int[] cells, int[] index, int i) => ref cells[index[i]];

    [GpuDeviceFunction]
    public static ref int IndirectSpan(Span<int> cells, int[] index, int i) => ref cells[index[i]];

    [GpuDeviceFunction]
    public static ref int IndirectShared(SharedMemory<int> cells, int[] index, int i) => ref cells[index[i]];

    [GpuDeviceFunction]
    public static ref int IndirectField(HeldReferenceCells cells, int[] index, int i) => ref cells.Values[index[i]];

    [GpuDeviceFunction]
    public static ref readonly int IndirectReadOnly(int[] cells, int[] index, int i) => ref cells[index[i]];

    [GpuDeviceFunction]
    public static ref StableReferencePair IndirectPair(StableReferencePair[] cells, int[] index, int i) =>
        ref cells[index[i]];

    [GpuDeviceFunction]
    public static HeldReferenceView MakeView(int[] index, int i) => new(index, i);

    [GpuDeviceFunction]
    public static int AddSeen(HeldReferenceView view, int value) => view.Seen + view.Value + value;

    [GpuDeviceFunction]
    public static void AddTo(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static int Sum(in int first, int second) => (first * 100) + second;

    [GpuDeviceFunction]
    public static void AddBoth(ref int first, ref int second, int value)
    {
        first += value;
        second += value * 100;
    }

    // Moves the index before each barrier, so a selection that a resume repeats names another element
    [GpuDeviceFunction]
    public static void AddWhileMoving(ref int target, int[] index, int value)
    {
        int i = ThreadIndex.X;
        target += value;
        index[i] = (i + 1) % BlockDimension.X;
        Gpu.SyncThreads();
        target += value * 100;
        index[i] = (i + 2) % BlockDimension.X;
        Gpu.SyncThreads();
        target += value * 10_000;
    }

    [GpuDeviceFunction]
    public static int ReadWhileMoving(in int source, int[] index)
    {
        int i = ThreadIndex.X;
        int first = source;
        index[i] = (i + 1) % BlockDimension.X;
        Gpu.SyncThreads();
        return (first * 100) + source;
    }

    [GpuDeviceFunction]
    public static void AddInSpan(Span<int> cells, int[] index, int[] scratch, int i) =>
        AddTo(ref IndirectSpan(cells, index, i), MoveThenExchange(index, scratch, i));

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BeforeASplitKernel(int[] scratch, int[] index, int[] result, int form)
    {
        int i = ThreadIndex.X;
        index[i] = i;
        Gpu.SyncThreads();
        if (form == 0)
        {
            AddTo(ref Indirect(result, index, i), MoveThenExchange(index, scratch, i));
        }
        else if (form == 1)
        {
            var cells = new HeldReferenceCells { Values = index };
            cells.Values = result;
            AddTo(ref IndirectField(cells, index, i), MoveThenExchange(index, scratch, i));
        }
        else if (form == 2)
        {
            AddTo(ref IndirectSpan(result, index, i), MoveThenExchange(index, scratch, i));
        }
        else if (form == 3)
        {
            AddTo(ref (index[i] == i ? ref result[i] : ref scratch[i]), MoveThenExchange(index, scratch, i));
        }
        else if (form == 4)
        {
            AddInSpan(result, index, scratch, i);
        }
        else
        {
            Gpu.AtomicAdd(ref Indirect(result, index, i), MoveThenExchange(index, scratch, i));
        }
    }

    // Each form gives what Exchange returns: a view made after the split has seen the index of the next thread
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void RefStructKernel(int[] scratch, int[] index, int[] result, int form)
    {
        int i = ThreadIndex.X;
        index[i] = i;
        Gpu.SyncThreads();
        if (form == 0)
        {
            result[i] = AddSeen(new HeldReferenceView(index, i) { Value = MoveThenExchange(index, scratch, i) }, -i);
        }
        else if (form == 1)
        {
            result[i] = AddSeen(new HeldReferenceView(index, i), MoveThenExchange(index, scratch, i)) - i;
        }
        else if (form == 2)
        {
            result[i] = AddSeen(MakeView(index, i) with { Value = MoveThenExchange(index, scratch, i) }, -i);
        }
        else
        {
            HeldReferenceSpan holder = default;
            holder.Cells = result;
            AddWhileMoving(ref holder.Cells[index[i]], index, 1);
            result[i] += Exchange(scratch, i) - 10_101;
        }
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void OfAWaitingCallKernel(int[] index, StableReferencePair[] pairs, int[] result)
    {
        int i = ThreadIndex.X;
        index[i] = i;
        Gpu.SyncThreads();
        AddWhileMoving(ref IndirectPair(pairs, index, i).Second, index, 1);
        result[i] = pairs[i].Second;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ReadOnlyOfAWaitingCallKernel(int[] cells, int[] index, int[] result)
    {
        int i = ThreadIndex.X;
        cells[i] = i + 1;
        index[i] = i;
        Gpu.SyncThreads();
        result[i] = ReadWhileMoving(in IndirectReadOnly(cells, index, i), index);
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedMemoryKernel(int[] scratch, int[] index, int[] result)
    {
        int i = ThreadIndex.X;
        var cells = new SharedMemory<int>(32);
        cells[i] = i + 1;
        index[i] = i;
        Gpu.SyncThreads();
        result[i] = Sum(in IndirectShared(cells, index, i), MoveThenExchange(index, scratch, i));
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void TwoReferencesInALoopKernel(int[] scratch, int[] index, int[] cells, int[] result)
    {
        int i = ThreadIndex.X;
        for (int round = 0; round < 3; round++)
        {
            index[i] = i;
            Gpu.SyncThreads();
            AddBoth(ref Indirect(result, index, i), ref Indirect(cells, index, i), MoveThenExchange(index, scratch, i));
            Gpu.SyncThreads();
        }

        result[i] += cells[i];
    }
}
