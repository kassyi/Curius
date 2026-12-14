using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class CrossBarrierGotoKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ForwardGotoAcrossBarrierKernel(int[] buffer)
    {
        buffer[0] = 1;
        // CURI0040: goto jumps over a barrier
        goto Skip;

        Gpu.SyncThreads();

    Skip:
        buffer[0] = 2;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void BackwardGotoAcrossBarrierKernel(int[] buffer)
    {
    LoopStart:
        buffer[0]++;
        Gpu.SyncThreads();

        if (buffer[0] < 10)
        {
            // CURI0040: goto jumps backward across a barrier
            goto LoopStart;
        }
    }
}
