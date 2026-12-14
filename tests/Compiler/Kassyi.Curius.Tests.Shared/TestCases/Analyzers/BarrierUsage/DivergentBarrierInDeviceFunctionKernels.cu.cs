using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class DivergentBarrierInDeviceFunctionKernels
{
    [GpuDeviceFunction]
    public static void WaitIfFirstHalf(int[] buffer)
    {
        if (ThreadIndex.X < 16)
        {
            // CURI0037: divergent barrier inside a device function
            Gpu.SyncThreads();
        }

        // The threads that skip the barrier above meet the others here
        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void CallerKernel(int[] buffer)
    {
        WaitIfFirstHalf(buffer);
    }
}
