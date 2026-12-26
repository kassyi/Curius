using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class RefReturnArgumentKernels
{
    [GpuDeviceFunction]
    public static ref int Select(ref int first, ref int second, int[] buffer) =>
        ref (buffer[0] > 0 ? ref first : ref second);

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
        int first = 1;
        int second = 2;
        // CURI0062: the reference would be computed again on every resume, from memory that the callee may have changed, and
        // no frame can keep the address of a variable of the kernel
        IncrementAcrossBarrier(ref Select(ref first, ref second, buffer));
        buffer[ThreadIndex.X] = first + second;
    }
}
