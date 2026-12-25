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
        // CURI0041: p is read after the barrier
        PointedSpanHolder afterBarrier = default;
        int* p = &afterBarrier.X;
        Gpu.SyncThreads();
        o[0] = *p;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void CopyReadAfterBarrierKernel(int[] o)
    {
        // CURI0041: q, a copy of p, is read after the barrier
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
        // CURI0041: the buffer becomes a pointer to its first element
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

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void BufferReplacedBeforeBarrierKernel(int[] o)
    {
        // The pointer no longer holds the buffer at the barrier
        PointedSpanHolder r = default;
        int* p = r.B;
        p[1] = 5;
        int a = p[1];
        p = null;
        Gpu.SyncThreads();
        o[0] = p == null ? a : 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void BufferOnOnePathKernel(int[] o, int n)
    {
        // CURI0041: one path to the barrier keeps the buffer
        PointedSpanHolder r = default;
        int* p = r.B;
        if (n > 0)
        {
            p = null;
        }

        Gpu.SyncThreads();
        o[0] = p == null ? 0 : *p;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void BufferThroughPointerKernel(int[] o)
    {
        // CURI0041: the buffer of the struct that q points to; q itself is not read after the barrier
        PointedSpanHolder r = default;
        PointedSpanHolder* q = &r;
        int* p = q->B + 1;
        int* c = p;
        Gpu.SyncThreads();
        o[0] = *c;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void BufferSetInLoopKernel(int[] o, int n)
    {
        // CURI0041: the buffer of one iteration is read after the barrier of the next
        PointedSpanHolder r = default;
        int* p = null;
        for (int i = 0; i < n; i++)
        {
            Gpu.SyncThreads();
            o[i] = p == null ? 0 : *p;
            p = r.B;
        }
    }
}
