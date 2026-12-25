using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public unsafe ref struct PointedSpanHolder
{
    public Span<int> S;
    public int X;
    public fixed int B[2];
}

public static unsafe partial class CrossBarrierRefStructPointerKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ReadAfterBarrierKernel(int[] o)
    {
        // CURI0039: p is read after the barrier
        PointedSpanHolder afterBarrier = default;
        int* p = &afterBarrier.X;
        Gpu.SyncThreads();
        o[0] = *p;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void CopyReadAfterBarrierKernel(int[] o)
    {
        // CURI0039: q, a copy of p, is read after the barrier
        PointedSpanHolder copied = default;
        int* p = &copied.B[0];
        int* q;
        q = (int*)(p + 1);
        Gpu.SyncThreads();
        o[0] = *q;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void BufferReadAfterBarrierKernel(int[] o)
    {
        // CURI0039: the buffer becomes a pointer to its first element
        PointedSpanHolder buffer = default;
        int* p = buffer.B;
        Gpu.SyncThreads();
        o[0] = *p;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReadBeforeBarrierKernel(int[] o)
    {
        PointedSpanHolder r = default;
        int* p = &r.X;
        *p = 5;
        o[0] = *p;
        Gpu.SyncThreads();
        o[1] = 5;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void AddressTakenAfterBarrierKernel(int[] o)
    {
        Gpu.SyncThreads();
        PointedSpanHolder r = default;
        int* p = &r.X;
        o[0] = *p + *&r.X;
    }
}
