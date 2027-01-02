using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct SplitPatternResource : IDisposable
{
    public int[] Log;
    public int Value;

    public void Dispose() => Log[0] = Value;
}

// CURI0062 for a wait that reads a pattern variable of the same initializer: the state after the split does not have it
public static partial class UsingSplitPatternKernels
{
    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PatternVariableOnStateMachine(int[] log)
    {
        using SplitPatternResource a = new SplitPatternResource { Log = log, Value = 1 },
            b = new SplitPatternResource { Log = log, Value = log[1] is int p ? Wait(p) : 0 };
        log[2] = b.Value;
    }

    // Not reported: the kernel leaves the model to Curius and runs on stacks
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PatternVariableOnStacks(int[] log)
    {
        using SplitPatternResource a = new SplitPatternResource { Log = log, Value = 1 },
            b = new SplitPatternResource { Log = log, Value = log[1] is int p ? Wait(p) : 0 };
        log[2] = b.Value;
    }
}
