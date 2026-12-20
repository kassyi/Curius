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

/// <summary>A resource whose <c>Dispose</c> divides by zero, a check that the release build keeps.</summary>
public struct DivisionFailingResource : IDisposable
{
    public int[] Data;
    public int Divisor;

    public void Dispose()
    {
        Data[0] = 10 / Divisor;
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

    // Thread 0 of block 0 fails in the body of its using, whose Dispose waits at an mbarrier for the arrivals of the other
    // threads of its block. Those threads arrive only after the grid barrier, whose block barrier waits for thread 0,
    // which is in the Dispose: a wait for a wait across two kinds of barrier. The threads of block 1 wait at the grid
    // barrier for block 0. Thread 0 never reaches the grid barrier, so no run without a failure completes
    [GpuKernel(Cooperative = true)]
    public static unsafe void DisposeWaitsForMatesAtGridBarrierKernel(int[] keys, int[] result)
    {
        int tid = ThreadIndex.X;
        int index = BlockIndex.X * BlockDimension.X + tid;
        var barrier = new SharedMemory<ulong>(1);
        if (tid == 0)
        {
            Gpu.MBarrierInit(ref barrier[0], (uint)BlockDimension.X - 1);
        }

        Gpu.SyncThreads();
        if (tid == 0 && BlockIndex.X == 0)
        {
            fixed (ulong* p = &barrier[0])
            {
                using (var r = new OwnArrivalWaitingResource { Barrier = p })
                {
                    result[0] = keys[0] switch { 0 => 1, 1 => 2 };
                }
            }
        }
        else
        {
            Gpu.SyncGrid();
            fixed (ulong* p = &barrier[0])
            {
                Gpu.MBarrierArrive(ref *p);
            }

            result[index] = tid + 1;
        }
    }

    // The body of thread 0 fails a switch expression, then its Dispose divides by zero: the second failure
    // replaces the first, as C# throws the exception of a finally block instead of the one in flight
    [GpuKernel]
    public static void DisposeFailsAfterCheckKernel(int[] keys, int[] data, int[] result)
    {
        int tid = ThreadIndex.X;
        if (tid == 0)
        {
            using (var r = new DivisionFailingResource { Data = data, Divisor = data[1] })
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
