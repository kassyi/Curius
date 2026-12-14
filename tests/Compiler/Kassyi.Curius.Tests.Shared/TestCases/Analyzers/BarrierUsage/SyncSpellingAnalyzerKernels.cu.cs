using System.Collections.Generic;
using Kassyi.Curius.Core;
using static Kassyi.Curius.Core.Gpu;
using G = Kassyi.Curius.Core.Gpu;
using W = Kassyi.Curius.Core.Warp;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

// The barrier is recognized by its symbol however it is spelled (#503)
public static partial class SyncSpellingAnalyzerKernels
{
    // CURI0042: a barrier through using static in a method that is not a kernel or device function
    public static void HostHelper()
    {
        SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void UsingStaticInBranchKernel(int[] buffer)
    {
        if (ThreadIndex.X < 16)
        {
            SyncThreads(); // CURI0037
        }

        // The threads that skip the barrier above meet the others here
        SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void AliasInBranchKernel(int[] buffer)
    {
        if (ThreadIndex.X < 16)
        {
            G.SyncThreads(); // CURI0037
        }

        // The threads that skip the barrier above meet the others here
        G.SyncThreads();
    }

    [GpuDeviceFunction]
    public static void SyncQualified() => Kassyi.Curius.Core.Gpu.SyncThreads();

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void QualifiedDeviceFunctionInBranchKernel(int[] buffer)
    {
        if (ThreadIndex.X < 16)
        {
            SyncQualified(); // CURI0037: the callee reaches a block barrier
        }

        // The threads that skip the barrier above meet the others here
        SyncQualified();
    }

    [GpuDeviceFunction]
    public static IEnumerable<int> ShuffledValues(int count)
    {
        for (int i = 0; i < count; i++)
        {
            yield return W.ShuffleDownSync(0xFFFFFFFFu, i, 1u); // CURI0072: a shuffle splits the state machine
        }
    }

    [GpuDeviceFunction]
    public static void GridSync() => Gpu.SyncGrid();

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void GridSyncDeviceFunctionInBranchKernel(int[] buffer)
    {
        if (ThreadIndex.X < 16)
        {
            GridSync(); // CURI0037: the callee reaches a grid barrier, which every thread must reach as well
        }

        // The threads that skip the barrier above meet the others here
        GridSync();
    }
}
