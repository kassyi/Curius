using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class RefReturnArgumentKernels
{
    [GpuDeviceFunction]
    public static ref int Select(int[] buffer, int index) => ref buffer[index];

    [GpuDeviceFunction]
    public static void IncrementAcrossBarrier(ref int value)
    {
        value += 1;
        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefReturnArgumentKernel(int[] buffer)
    {
        // CURI0062: the reference would be computed again on every resume, with an index that the callee may have changed
        IncrementAcrossBarrier(ref Select(buffer, buffer[ThreadIndex.X]));
    }
}
