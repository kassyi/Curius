using System;
using Kassyi.Curius.Core;

namespace ManagedRaceWaitingValueGeneratorCases;

public struct Cell
{
    public int Value;
}

[SkipSnapshotConsistency("Input for ManagedRaceRangeGeneratorTests")]
public static partial class WaitingValueKernels
{
    // Writes whose value waits for the other threads but that the assignment form does not cover: the compound
    // assignment of a field and of an element, the deconstruction and the out parameter are marked as not checked; the
    // simple assignments of a call that waits and the ones whose value does not wait are not
    [GpuKernel]
    public static void MarksKernel(Span<Cell> cells, Span<int> s, out int x, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value += WaitFor(1);
        s[t] += WaitFor(1);
        (cells[t].Value, s[t]) = (WaitFor(1), 2);
        x = WaitFor(1);
        cells[t].Value = WaitFor(1);
        cells[t].Value = 5;
        s[t] += 3;
        a[t] = WaitFor(2);
    }

    [GpuDeviceFunction]
    private static int WaitFor(int value)
    {
        Gpu.SyncThreads();
        return value;
    }
}
