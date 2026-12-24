using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class CrossBarrierLocalPointerKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public unsafe static void CrossBarrierStackallocKernel()
    {
        int* localArr = stackalloc int[10];
        localArr[0] = 1;

        // The CPU state machine keeps the stackalloc block in its frame
        Gpu.SyncThreads();

        localArr[0] = 2;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public unsafe static void CrossBarrierLocalAddressKernel()
    {
        int localVal = 42;
        int* ptr = &localVal;

        // The CPU state machine keeps the local in its frame
        Gpu.SyncThreads();

        *ptr = 100;
    }
}
