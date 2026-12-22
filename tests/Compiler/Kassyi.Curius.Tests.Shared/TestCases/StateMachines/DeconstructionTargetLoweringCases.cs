using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.StateMachines;

/// <summary>
/// Kernels that reach <c>Warp.ActiveMask()</c> and hold a deconstruction whose value holds a split point: the stack
/// body binds each target before the value, as C# evaluates them.
/// </summary>
public static class DeconstructionTargetLoweringCases
{
    private const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static ref int SlotOf(ref int slot, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref slot;
    }

    [GpuDeviceFunction]
    public static int Reduce(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 2;
        return 7;
    }

    // An element of a span that the value reassigns: bound to a reference first
    [GpuKernel]
    public static void SpanTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        Span<int> v = result.AsSpan(t, 1);
        int x;
        (v[0], x) = ((v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    // The array and the index of an element that the value reassigns: evaluated into temporaries first
    [GpuKernel]
    public static void ArrayTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int[] arr = result;
        int x;
        (arr[t], x) = ((arr = log)[t] + Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    // A target that a call returns by reference: called once, before the value
    [GpuKernel]
    public static void RefCallTargetKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int slot = 0;
        int x;
        (SlotOf(ref slot, log, i), x) = (Reduce(log, i), 1);
        result[i] = slot + x - 1;
    }

    // The index of a target that an earlier target writes: read in place, after that write
    [GpuKernel]
    public static void EarlierTargetWritesIndexKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 0;
        (log[i = t], result[i]) = (Warp.ShuffleSync(Full, t, 0), 1);
    }

    // The split runs on one branch of the value: the target is bound before the branch
    [GpuKernel]
    public static void ConditionalValueKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int slot = 0;
        int x;
        (SlotOf(ref slot, log, i), x) = (i > 0 ? Reduce(log, i) : 0, 1);
        result[i] = slot + x - 1;
    }

    // The split is in a later target, and an element before a split in a later element is read first
    [GpuKernel]
    public static void LaterTargetAndElementKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int slot = 0;
        int p = 1;
        (SlotOf(ref slot, log, i), result[Reduce(log, i)]) = (p, Warp.ShuffleSync(Full, p = 3, 0));
        result[i] = slot;
    }

    // The value of ??= runs only when the target is null, which is selected once
    [GpuKernel]
    public static void CoalesceKernel(int?[] cells, int[] log)
    {
        int i = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        cells[i] ??= (i = 0) + Reduce(log, 0);
    }

    // The targets are locals: nothing to bind
    [GpuKernel]
    public static void LocalTargetsKernel(int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int a;
        int b;
        (a, b) = (Warp.ShuffleSync(Full, t, 0), 1);
        result[t] = a + b;
    }
}
