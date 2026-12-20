using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>A resource whose <c>Dispose</c> waits at a block barrier that counts a fixed number of arrivals.</summary>
public unsafe struct BarrierWaitingResource : IDisposable
{
    public ulong* Barrier;
    public int[] Log;

    public void Dispose()
    {
        Log[0] = 1;
        Gpu.MBarrierArrive(ref *Barrier);
        Gpu.MBarrierWait(ref *Barrier, 0);
        Log[1] = 1;
    }
}

/// <summary>A resource whose <c>Dispose</c> waits at an mbarrier for an arrival that its own thread makes in the body.</summary>
public unsafe struct OwnArrivalWaitingResource : IDisposable
{
    public ulong* Barrier;

    public void Dispose()
    {
        Gpu.MBarrierWait(ref *Barrier, 0);
    }
}

/// <summary>A resource whose <c>Dispose</c> waits at the grid barrier.</summary>
public struct GridBarrierWaitingResource : IDisposable
{
    public void Dispose()
    {
        Gpu.SyncGrid();
    }
}

/// <summary>A resource whose <c>Dispose</c> fails an index check.</summary>
public struct IndexFailingResource : IDisposable
{
    public int[] Data;
    public int Index;

    public void Dispose()
    {
        Data[Index] = 1;
    }
}

/// <summary>
/// Kernels for <see cref="UsingUnwindBarrierTests"/>: a thread that fails inside a <c>using</c> whose <c>Dispose</c>
/// waits at an mbarrier until a slow thread arrives.
/// </summary>
[SkipSnapshotConsistency]
public static partial class UsingUnwindBarrierKernels
{
    /// <summary>The key that makes a thread fail.</summary>
    public const int FailKey = 2;

#pragma warning disable CS8509 // The switch expression below has no arm for the failing key on purpose
    // Thread 0 fails in the body of its using (keys[0] is 2) and its Dispose waits at the mbarrier of the block; thread
    // 32 arrives only after spin reads, so the wait polls many times, and its abort check runs, before it completes
    [GpuKernel]
    public static unsafe void DisposeWaitsAtMBarrierKernel(int[] keys, int[] log, int[] result, int spin)
    {
        int tid = ThreadIndex.X;
        var barrier = new SharedMemory<ulong>(1);
        if (tid == 0)
        {
            Gpu.MBarrierInit(ref barrier[0], (uint)BlockDimension.X);
        }

        Gpu.SyncThreads();
        fixed (ulong* p = &barrier[0])
        {
            if (tid == 0)
            {
                using (var r = new BarrierWaitingResource { Barrier = p, Log = log })
                {
                    result[0] = keys[0] switch { 0 => 1, 1 => 2 };
                }
            }
            else
            {
                int acc = 0;
                if (tid == 32)
                {
                    for (int i = 0; i < spin; i++)
                    {
                        acc += keys[i & 3];
                    }
                }

                result[tid] = acc + 1;
                Gpu.MBarrierArrive(ref *p);
                Gpu.MBarrierWait(ref *p, 0);
            }
        }
    }

    // Every thread arrives at the mbarrier of the block in the body of its using and waits for the other arrivals in
    // its Dispose. A thread whose key is FailKey fails before its arrival, so the barrier never completes: the wait of
    // the failing thread is for its own missing arrival, and the others wait for it as well
    [GpuKernel]
    public static unsafe void DisposeWaitsForOwnArrivalKernel(int[] keys, int[] result)
    {
        int tid = ThreadIndex.X;
        var barrier = new SharedMemory<ulong>(1);
        if (tid == 0)
        {
            Gpu.MBarrierInit(ref barrier[0], (uint)BlockDimension.X);
        }

        Gpu.SyncThreads();
        fixed (ulong* p = &barrier[0])
        {
            using (var r = new OwnArrivalWaitingResource { Barrier = p })
            {
                int value = keys[tid] switch { 0 => tid + 1, 1 => -tid - 1 };
                Gpu.MBarrierArrive(ref *p);
                result[tid] = value;
            }
        }
    }

    // Block 0: its thread 0 fails in the body of a using whose Dispose waits at the grid barrier, and the other threads
    // of the block wait at an mbarrier for the arrival of thread 0 that it never makes. Block 1 waits at the grid
    // barrier. The block barrier inside the grid barrier waits for the threads of block 0 that wait at the mbarrier
    [GpuKernel(Cooperative = true)]
    public static unsafe void DisposeAtGridBarrierKernel(int[] keys, int[] result)
    {
        int tid = ThreadIndex.X;
        int index = BlockIndex.X * BlockDimension.X + tid;
        var barrier = new SharedMemory<ulong>(1);
        if (tid == 0)
        {
            Gpu.MBarrierInit(ref barrier[0], (uint)BlockDimension.X);
        }

        Gpu.SyncThreads();
        if (BlockIndex.X == 0)
        {
            fixed (ulong* p = &barrier[0])
            {
                if (tid == 0)
                {
                    using (var r = new GridBarrierWaitingResource())
                    {
                        int value = keys[0] switch { 0 => 1, 1 => 2 };
                        Gpu.MBarrierArrive(ref *p);
                        result[0] = value;
                    }
                }
                else
                {
                    Gpu.MBarrierArrive(ref *p);
                    Gpu.MBarrierWait(ref *p, 0);
                    result[index] = tid + 1;
                }
            }
        }
        else
        {
            Gpu.SyncGrid();
            result[index] = tid + 1;
        }
    }

    // The body of thread 0 fails a switch expression, then its Dispose fails an index check: the second failure
    // replaces the first, as C# throws the exception of a finally block instead of the one in flight
    [GpuKernel]
    public static void DisposeFailsAfterCheckKernel(int[] keys, int[] data, int[] result)
    {
        int tid = ThreadIndex.X;
        if (tid == 0)
        {
            using (var r = new IndexFailingResource { Data = data, Index = data.Length + 5 })
            {
                result[0] = keys[0] switch { 0 => 1, 1 => 2 };
            }
        }
        else
        {
            result[tid] = tid + 1;
        }
    }
#pragma warning restore CS8509
}
