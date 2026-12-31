using System;
using Kassyi.Curius.Core;

namespace ManagedRaceWaitingMemberGeneratorCases;

public struct Cell
{
    public int Value;
}

// The members that wait are device functions: a member of a struct that reaches a barrier without the attribute puts
// its kernel in the state machine form (a constructor cannot carry the attribute, so none is used here)
public partial struct WaitingBox
{
    public int V;

    public int Waited
    {
        [GpuDeviceFunction]
        get
        {
            Gpu.SyncThreads();
            return V;
        }
    }

    [GpuDeviceFunction]
    public static WaitingBox operator +(WaitingBox left, WaitingBox right)
    {
        Gpu.SyncThreads();
        return new WaitingBox { V = left.V + right.V };
    }

    // The implicit conversion that waits: the syntax of its use shows no call
    [GpuDeviceFunction]
    public static implicit operator int(WaitingBox box)
    {
        Gpu.SyncThreads();
        return box.V;
    }

    // The truth operators and the operator & that && is built from: only operator false waits
    public static WaitingBox operator &(WaitingBox left, WaitingBox right) => new() { V = left.V & right.V };

    public static WaitingBox operator |(WaitingBox left, WaitingBox right) => new() { V = left.V | right.V };

    public static bool operator true(WaitingBox box) => box.V != 0;

    [GpuDeviceFunction]
    public static bool operator false(WaitingBox box)
    {
        Gpu.SyncThreads();
        return box.V == 0;
    }
}

[SkipSnapshotConsistency("Input for ManagedRaceRangeGeneratorTests")]
public static partial class WaitingMemberKernels
{
    // The wait is behind an operator and a property getter of the user's code, where the syntax of the value shows no
    // call (the kernel names no barrier in its body, so the one at the end puts it in the stack form)
    [GpuKernel]
    public static void ImplicitMarksKernel(Span<Cell> cells, WaitingBox box, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value = (box + box).V;
        cells[t].Value = box.Waited;
        a[t] = 1;
        Gpu.SyncThreads();
    }

    // The wait is behind the implicit conversion of the value and behind the truth operator of && and ||
    [GpuKernel]
    public static void ImplicitConversionAndTruthKernel(Span<Cell> cells, WaitingBox box, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value = box;
        cells[t].Value = (box && box).V;
        cells[t].Value = (box || box).V;
        a[t] = 1;
        Gpu.SyncThreads();
    }
}
