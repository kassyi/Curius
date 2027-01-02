using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct SplitInitializerResource : IDisposable
{
    public int[] Log;
    public int Value;

    public void Dispose() => Log[0] = Value;
}

// CURI0003 for a barrier in an initializer of a using that the lowering cannot keep in the C# order: the initializer
// declares a pattern variable, or holds a switch expression in front of the split
public static partial class UsingSplitInitializerKernels
{
    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Join(int first, int second) => (first * 7) + second;

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PatternVariableKernel(int[] log)
    {
        using (var a = new SplitInitializerResource { Log = log, Value = log[1] is int p ? Wait(p) : 0 })
        {
            log[2] = a.Value;
        }
    }

    [GpuKernel]
    public static void SwitchBeforeSplitKernel(int[] log)
    {
        using (var a = new SplitInitializerResource
               {
                   Log = log,
                   Value = Join(log[1] switch { 0 => 4, _ => 6 }, Wait(5))
               })
        {
            log[2] = a.Value;
        }
    }

    [GpuDeviceFunction]
    private static void SwitchBeforeSplit(int[] log)
    {
        using (var a = new SplitInitializerResource
               {
                   Log = log,
                   Value = Join(log[1] switch { 0 => 4, _ => 6 }, Wait(5))
               })
        {
            log[2] = a.Value;
        }
    }

    [GpuKernel]
    public static void DeviceFunctionKernel(int[] log) => SwitchBeforeSplit(log);

    // Not reported: the lowering keeps the order of these
    [GpuKernel]
    public static void LaterInitializerKernel(int[] log)
    {
        using (SplitInitializerResource a = new SplitInitializerResource { Log = log, Value = 1 },
               b = new SplitInitializerResource { Log = log, Value = Join(log[1], Wait(5)) })
        {
            log[2] = a.Value + b.Value;
        }

        using (new SplitInitializerResource { Log = log, Value = Wait(6) })
        {
            log[3] = 1;
        }
    }

    // The when clause is reported, and the using in its section adds no error to it. Without the model it runs on
    // stacks
    [GpuKernel(CpuExecutionModel.StateMachine)]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UsingInSwitchWithWhen(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        switch (a[tid])
        {
            case 1 when a[0] == 1:
                {
                    using SplitInitializerResource first = new SplitInitializerResource { Log = o, Value = 1 },
                        second = new SplitInitializerResource { Log = o, Value = Wait(first.Value) };
                    o[tid] = second.Value;
                    break;
                }
            default:
                o[tid] = 0;
                break;
        }
    }

    // The state machine cannot keep the order of a declaration either: CURI0062 when the kernel asks for it, and stacks
    // when it does not
    [GpuKernel(CpuExecutionModel.StateMachine)]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DeclarationOnStateMachine(int[] log)
    {
        {
            Gpu.SyncThreads();
            using SplitInitializerResource a = new SplitInitializerResource { Log = log, Value = 1 },
                b = new SplitInitializerResource
                {
                    Log = log,
                    Value = Join(log[1] switch { 0 => 4, _ => 6 }, Wait(5))
                };
            log[2] = b.Value;
        }
    }

    [GpuKernel]
    public static void DeclarationOnStacks(int[] log)
    {
        {
            Gpu.SyncThreads();
            using SplitInitializerResource a = new SplitInitializerResource { Log = log, Value = 1 },
                b = new SplitInitializerResource
                {
                    Log = log,
                    Value = Join(log[1] switch { 0 => 4, _ => 6 }, Wait(5))
                };
            log[2] = b.Value;
        }
    }

    [GpuDeviceFunction]
    private static int WaitAfterWrite(int[] log, int value)
    {
        log[1] = value;
        Gpu.SyncThreads();
        return value;
    }

    // Not reported: the wait gets the value of an element, not the array, and the member copy runs nothing
    [GpuKernel(CpuExecutionModel.StateMachine)]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementGivenToWaitOnStateMachine(int[] log)
    {
        using SplitInitializerResource a = new SplitInitializerResource { Log = log, Value = 1 },
            b = new SplitInitializerResource
            {
                Log = log,
                Value = Join(log[1] switch { 0 => 4, _ => 6 }, Wait(log[2]))
            },
            c = a with { Value = Wait(5) };
        log[2] = b.Value + c.Value;
    }

    // Not reported: the switch expression gives the same value after the wait
    [GpuKernel(CpuExecutionModel.StateMachine)]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void OperandWithoutEffectOnStateMachine(int[] log, int x)
    {
        using SplitInitializerResource a = new SplitInitializerResource { Log = log, Value = 1 },
            b = new SplitInitializerResource
            {
                Log = log,
                Value = Join(x switch { 0 => 4, _ => 6 }, WaitAfterWrite(log, 5))
            };
        log[2] = b.Value;
    }

    // Reported: the constructor runs before the split in the value of the member
    [GpuKernel]
    public static void ConstructorBeforeSplitKernel(int[] log)
    {
        using (var a = new ConstructedInitializerResource(log) { Value = Wait(5) })
        {
            log[2] = a.Value;
        }
    }
}

public struct ConstructedInitializerResource : IDisposable
{
    public int[] Log;
    public int Value;

    public ConstructedInitializerResource(int[] log)
    {
        Log = log;
        Value = 0;
        log[4] = 1;
    }

    public void Dispose() => Log[0] = Value;
}
