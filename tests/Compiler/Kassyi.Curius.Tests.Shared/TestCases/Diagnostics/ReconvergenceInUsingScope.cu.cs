using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct ReconvergenceScopeResource : IDisposable
{
    public int[] Log;

    public void Dispose() => Log[0] = 1;
}

[SkipSnapshotConsistency("Diagnostics case")]
public static partial class ReconvergenceInUsingScopeKernels
{
    // CURI0062: the lanes that the branch separates meet again in the scope, and the state machine cannot stop them there
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BranchInScopeKernel(int[] log)
    {
        int i = 0;
        while (true)
        {
            log[1] = (int)Warp.ActiveMask();
            i++;
            using var declaration = new ReconvergenceScopeResource { Log = log };
            if (i <= ThreadIndex.X)
            {
                continue;
            }

            log[2] = i;
            break;
        }
    }
}
