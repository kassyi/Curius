using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class CrossBarrierRefStructKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public unsafe static void CrossBarrierSpanKernel(int* buffer)
    {
        Span<int> localSpan = new Span<int>(buffer, 10);
        localSpan[0] = 1;

        // CURI0039: Span crosses barrier and is used afterwards
        Gpu.SyncThreads();

        localSpan[1] = 2;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void CrossBarrierRefLocalKernel(int[] buffer)
    {
        ref int first = ref buffer[0];
        first = 10;

        // CURI0039: ref local crosses barrier and is used afterwards
        Gpu.SyncThreads();

        first = 20;
    }
}
