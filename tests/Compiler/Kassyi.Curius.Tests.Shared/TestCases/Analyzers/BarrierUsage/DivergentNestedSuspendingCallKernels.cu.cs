using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class DivergentNestedSuspendingCallKernels
{
    [GpuDeviceFunction]
    public static void WaitForBlock()
    {
        Gpu.SyncThreads();
    }

    [GpuDeviceFunction]
    public static void WaitThroughHelper()
    {
        WaitForBlock();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void DivergentNestedCallKernel(int[] buffer)
    {
        if (ThreadIndex.X < 16)
        {
            // CURI0037: the barrier is two calls deep
            WaitThroughHelper();
        }

        // The threads that skip the barrier above meet the others here
        Gpu.SyncThreads();
    }
}
