using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct SplitOrderResource : IDisposable
{
    public int[] Log;
    public int Value;

    public void Dispose() => Log[0] = Value;
}

// CURI0062 on the state machine that the kernel asks for: a split point in the scope of a using declaration that the
// lowering keeps as a statement, or in an initializer that would run before the one in front of it
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class UsingSplitOrderKernels
{
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LabeledDeclarationKernel(int[] log)
    {
        labeled:
        using var declaration = new SplitOrderResource { Log = log };
        Gpu.SyncThreads();
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LaterInitializerInCheckedBlockKernel(int[] log)
    {
        checked
        {
            using SplitOrderResource first = new SplitOrderResource { Log = log, Value = 1 },
                second = new SplitOrderResource
                {
                    Log = log,
                    Value = Warp.ShuffleSync(0xFFFFFFFFu, 2, 0)
                };
            log[1] = 3;
        }
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LaterInitializerAfterBarrierKernel(int[] log)
    {
        {
            Gpu.SyncThreads();
            using SplitOrderResource first = new SplitOrderResource { Log = log, Value = 1 },
                second = new SplitOrderResource { Log = log, Value = Warp.ShuffleSync(0xFFFFFFFFu, 2, 0) };
            log[1] = 3;
        }
    }
}
