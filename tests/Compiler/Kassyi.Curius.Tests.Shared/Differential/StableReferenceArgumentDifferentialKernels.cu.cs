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
}
