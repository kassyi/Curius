using System;
using Kassyi.Curius.Core;

namespace MemberCopyOnStacks;

public partial struct Money
{
    public int Cents;

    [GpuOperatorMacro(typeof(Money), nameof(Add))]
    public static Money operator +(Money left, Money right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref Money result, Money left, Money right) => result.Cents = left.Cents + right.Cents;
}

// The constructor needs a rewrite, and no copy can replace it
public partial struct Box
{
    public int V;

    public Box(int value)
    {
        Money c = default;
        c = new Money { Cents = value } + new Money { Cents = value };
        V = c.Cents;
    }
}

public static partial class Kernels
{
    // The span lives across the barrier, so the default model runs the kernel on stacks
    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void HeldSpan(int[] result)
    {
        Span<int> view = result;
        Gpu.SyncThreads();
        view[ThreadIndex.X] = new Box(3).V;
    }

    [GpuKernel(CpuExecutionModel.Stack), SkipSnapshotConsistency("Sad Path")]
    public static void AsksForStacks(int[] result)
    {
        Gpu.SyncThreads();
        result[ThreadIndex.X] = new Box(3).V;
    }

    [GpuKernel(CpuExecutionModel.StateMachine), SkipSnapshotConsistency("Sad Path")]
    public static void AsksForStateMachine(int[] result)
    {
        Gpu.SyncThreads();
        result[ThreadIndex.X] = new Box(3).V;
    }

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void NoBarrier(int[] result) => result[ThreadIndex.X] = new Box(3).V;

    [GpuDeviceFunction]
    public static void HeldInFunction(int[] result)
    {
        Span<int> view = result;
        Gpu.SyncThreads();
        view[ThreadIndex.X] = new Box(3).V;
    }

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void ThroughFunction(int[] result) => HeldInFunction(result);
}
