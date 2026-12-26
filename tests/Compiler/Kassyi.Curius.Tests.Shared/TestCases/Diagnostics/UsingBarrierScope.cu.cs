using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct BarrierScopeResource : IDisposable
{
    public int[] Log;

    public void Dispose() => Log[0] = 1;
}

public sealed class ClassScopeResource : IDisposable
{
    public void Dispose()
    {
    }
}

// CURI0003 for a barrier in the scope of a using: in a using statement, and after a using declaration of the same block,
// the body or a nested one
public static partial class UsingBarrierScopeKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void BarrierInUsingKernel(int[] log)
    {
        using (var statement = new BarrierScopeResource { Log = log })
        {
            Gpu.SyncThreads();
        }

        using var declaration = new BarrierScopeResource { Log = log };
        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void BarrierInNestedBlockKernel(int[] log)
    {
        {
            using var declaration = new BarrierScopeResource { Log = log };
            Gpu.SyncThreads();
        }
    }

    // Not reported: the using statement ends before the barrier, and the declaration comes after it in the body
    [GpuKernel]
    public static void BarrierOutsideUsingKernel(int[] log)
    {
        using (var statement = new BarrierScopeResource { Log = log })
        {
            log[1] = 1;
        }

        Gpu.SyncThreads();
        using var declaration = new BarrierScopeResource { Log = log };
        log[2] = 2;
    }

    // A class cannot be created in device code (CURI0001), and the using has no struct to dispose (CURI0003)
    [GpuKernel]
    public static void ClassResourceKernel(int[] log)
    {
        using (var resource = new ClassScopeResource())
        {
            log[0] = 1;
        }
    }

    // The declaration has a label
    [GpuKernel]
    public static void BarrierAfterLabeledUsingKernel(int[] log)
    {
        labeled:
        using var declaration = new BarrierScopeResource { Log = log };
        Gpu.SyncThreads();
    }

    // CURI0062: the lanes that the branch separates meet again in the scope, and the state machine cannot stop them there
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ReconvergenceInUsingScopeKernel(int[] log)
    {
        int i = 0;
        while (true)
        {
            log[1] = (int)Warp.ActiveMask();
            i++;
            using var declaration = new BarrierScopeResource { Log = log };
            if (i <= ThreadIndex.X)
            {
                continue;
            }

            log[2] = i;
            break;
        }
    }
}
