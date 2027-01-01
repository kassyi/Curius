using System;
using Kassyi.Curius.Core;

namespace ManagedRaceWaitingMemberGeneratorCases;

public struct Cell
{
    public int Value;
}

// The members that wait: a kernel that calls one runs on stacks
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

    public int WaitedOnSet
    {
        readonly get => V;

        [GpuDeviceFunction]
        set
        {
            Gpu.SyncThreads();
            V = value;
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

    // The wait is behind a setter: of an assignment, ++, an object initializer and a with expression inside the value
    [GpuKernel]
    public static void SetterKernel(Span<Cell> cells, WaitingBox box, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value = box.WaitedOnSet = t;
        cells[t].Value = box.WaitedOnSet++;
        cells[t].Value = new WaitingBox { WaitedOnSet = t }.V;
        cells[t].Value = (box with { WaitedOnSet = t }).V;
        a[t] = 1;
        Gpu.SyncThreads();
    }

    // The value that waits is in parentheses or checked(...); nameof does not run the getter that it names
    [GpuKernel]
    public static void WrappedKernel(Span<Cell> cells, WaitingBox box, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value = (box.Waited);
        cells[t].Value = ((box));
        cells[t].Value = checked(box.Waited);
        cells[t].Value = (box.WaitedOnSet = t);
        cells[t].Value = nameof(box.Waited).Length;
        a[t] = 1;
        Gpu.SyncThreads();
    }
}

/// <summary>A condition whose operator true waits.</summary>
public partial struct WaitingFlag
{
    public int V;

    [GpuDeviceFunction]
    public static bool operator true(WaitingFlag flag)
    {
        Gpu.SyncThreads();
        return flag.V != 0;
    }

    public static bool operator false(WaitingFlag flag) => flag.V == 0;
}

[SkipSnapshotConsistency("Input for ManagedRaceRangeGeneratorTests")]
public static partial class WaitingConditionKernels
{
    // The wait is behind the operator true of the condition of ?:
    [GpuKernel]
    public static void ConditionKernel(Span<Cell> cells, WaitingFlag flag, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value = flag ? 1 : 2;
        a[t] = 1;
        Gpu.SyncThreads();
    }
}
