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

/// <summary>
/// A resource whose <c>Dispose</c> waits at an mbarrier for an arrival that its own thread makes in the body, and counts
/// the threads that run on after the wait.
/// </summary>
public unsafe struct OwnArrivalWaitingResource : IDisposable
{
    public ulong* Barrier;
    public int[] Passed;

    public void Dispose()
    {
        Gpu.MBarrierWait(ref *Barrier, 0);
        Interlocked.Add(ref Passed[0], 1);
    }
}

/// <summary>
/// A resource whose <c>Dispose</c> raises a flag and waits at an mbarrier that no thread arrives at: only the record of
/// a failure ends the wait.
/// </summary>
public unsafe struct FlagRaisingWaitingResource : IDisposable
{
    public ulong* Barrier;
    public int[] Flag;

    public void Dispose()
    {
        Interlocked.Add(ref Flag[0], 1);
        Gpu.MBarrierWait(ref *Barrier, 0);
    }
}

/// <summary>
/// A resource whose <c>Dispose</c> raises a flag, waits until two threads are in a <c>Dispose</c>, and throws.
/// </summary>
public struct PairedThrowingResource : IDisposable
{
    public int[] Flag;

    public void Dispose()
    {
        Interlocked.Add(ref Flag[0], 1);
        while (Interlocked.Add(ref Flag[0], 0) < 2)
        {
        }

        throw new InvalidOperationException("dispose");
    }
}

/// <summary>A resource whose <c>Dispose</c> throws.</summary>
public struct ThrowingResource : IDisposable
{
    public int[] Data;

    public void Dispose()
    {
        if (Data[0] == 0)
        {
            throw new InvalidOperationException("dispose");
        }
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
    // 32 arrives only after spin reads, so the wait polls many times, and its abort check runs, before it completes.
    // Without spin, thread 0 waits for the count of arrived before it fails
    [GpuKernel]
    public static unsafe void DisposeWaitsAtMBarrierKernel(int[] keys, int[] log, int[] result, int spin, int[] arrived)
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
                // With no spin, thread 0 fails only after every other thread arrived, so its wait completes at once
                if (spin == 0)
                {
                    while (Interlocked.Add(ref arrived[0], 0) != BlockDimension.X - 1)
                    {
                    }
                }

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
                Interlocked.Add(ref arrived[0], 1);
                Gpu.MBarrierWait(ref *p, 0);
            }
        }
    }

    // Every thread arrives at the mbarrier of the block in the body of its using and waits for the other arrivals in
    // its Dispose. A thread whose key is FailKey fails before its arrival, so the barrier never completes: the wait of
    // the failing thread is for its own missing arrival, and the others wait for it as well
    [GpuKernel]
    public static unsafe void DisposeWaitsForOwnArrivalKernel(int[] keys, int[] result, int[] passed)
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
            using (var r = new OwnArrivalWaitingResource { Barrier = p, Passed = passed })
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
    public static unsafe void DisposeWaitsForMatesAtGridBarrierKernel(int[] keys, int[] result, int[] passed)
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
                using (var r = new OwnArrivalWaitingResource { Barrier = p, Passed = passed })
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

    // The body of thread 0 fails a switch expression, then its Dispose throws: the second failure
    // replaces the first, as C# throws the exception of a finally block instead of the one in flight
    [GpuKernel]
    public static void DisposeFailsAfterCheckKernel(int[] keys, int[] data, int[] result)
    {
        int tid = ThreadIndex.X;
        if (tid == 0)
        {
            using (var r = new ThrowingResource { Data = data })
            {
                result[0] = keys[0] switch { 0 => 1, 1 => 2 };
            }
        }
        else
        {
            result[tid] = tid + 1;
        }
    }

    // Thread 0 fails in the body of its using; its Dispose raises the flag, which comes after the record of its
    // failure, and waits until that record ends the wait. Thread 32, of another warp, spins on the flag and then throws
    // a different exception outside any using: that failure is not thread 0's own and does not replace its record
    [GpuKernel]
    public static unsafe void OtherWarpFailsAfterDisposeStartedKernel(int[] keys, int[] flag, int[] result)
    {
        int tid = ThreadIndex.X;
        var barrier = new SharedMemory<ulong>(1);
        if (tid == 0)
        {
            Gpu.MBarrierInit(ref barrier[0], 1u);
        }

        Gpu.SyncThreads();
        fixed (ulong* p = &barrier[0])
        {
            if (tid == 0)
            {
                using (var r = new FlagRaisingWaitingResource { Barrier = p, Flag = flag })
                {
                    result[0] = keys[0] switch { 0 => 1, 1 => 2 };
                }
            }
            else if (tid == 32)
            {
                while (Interlocked.Add(ref flag[0], 0) == 0)
                {
                }

                throw new ArgumentException("other");
            }
            else
            {
                result[tid] = tid + 1;
            }
        }
    }

    // Lane 5 fails in the body of its using and records first. Lane 3 fails after lane 5 raised the flag in its Dispose,
    // so its failure finds the record of lane 5. Both Dispose calls wait for each other and then throw, close to each
    // other in time: when the two lanes throw converged, the leader is lane 3 and the record is lane 5's, so lane 5 has
    // to replace it. (A Dispose cannot call a warp barrier, so the convergence is not forced)
    [GpuKernel]
    public static void ConvergedLanesFailInDisposeKernel(int[] keys, int[] flag, int[] result)
    {
        int tid = ThreadIndex.X;
        if (tid == 5)
        {
            using (var r = new PairedThrowingResource { Flag = flag })
            {
                result[5] = keys[5] switch { 0 => 1, 1 => 2 };
            }
        }
        else if (tid == 3)
        {
            while (Interlocked.Add(ref flag[0], 0) == 0)
            {
            }

            using (var r = new PairedThrowingResource { Flag = flag })
            {
                result[3] = keys[3] switch { 0 => 1, 1 => 2 };
            }
        }
        else
        {
            result[tid] = tid + 1;
        }
    }
#pragma warning restore CS8509
}
