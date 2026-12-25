using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using System;
using Kassyi.ZeroAlloc.Linq;
#endif

namespace Kassyi.Curius.Tests.Shared.Differential;

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
// The state machine cannot keep it in its frame: it holds a span
public unsafe ref struct LiftedSpanHolder
{
    public Span<int> S;
    public int X;
    public fixed int B[2];
}

public struct LiftedDisposable : IDisposable
{
    public int Lane;
    public int[] Out;

    public void Dispose() => Out[Lane] = (Out[Lane] * 10) + 1;
}

public struct LiftedConvertible
{
    public int Value;

    public static implicit operator int(LiftedConvertible source) => source.Value;
}
#endif

// Locals that CURI0039 and CURI0041 reject on the state machine, kept across Gpu.SyncThreads() where the kernel runs on
// CPU stacks. Each kernel runs one block of 32 threads; after the barrier a thread reads what it or another thread wrote
// before it, and no two threads write one element between two barriers
[SkipSnapshotConsistency("Built only where the kernels run on CPU stacks; the state machine would reject it")]
public static partial class StackLiftedLocalsDifferentialKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    public const int Threads = 32;

    // A span over the two elements of the thread, kept across the barrier, then a read of the neighbor's second element
    [GpuKernel]
    public static void SpanAcrossBarrierKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        Span<int> mine = data.AsSpan(t * 2, 2);
        mine[0] = t + 1;
        mine[1] = 3 * t;
        Gpu.SyncThreads();
        output[t] = (mine[0] * 100) + data[(((t + 1) & 31) * 2) + 1];
    }

    // A StackLinq chain made before the barrier and enumerated after it: it sees the writes of every thread
    [GpuKernel]
    public static void StackLinqChainAcrossBarrierKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        data[t] = t - 10;
        var chain = data.AsStackEnumerable().Where(static x => x > 0);
        Gpu.SyncThreads();
        output[t] = chain.Sum() + t;
    }

    // A ref local to the element of the thread, written before, between and after two barriers
    [GpuKernel]
    public static void RefLocalAcrossBarrierKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        ref int mine = ref data[t];
        mine = t * 5;
        Gpu.SyncThreads();
        int neighbor = data[(t + 1) & 31];
        Gpu.SyncThreads();
        mine += neighbor;
        output[t] = mine;
    }

    // A span parameter that the device function slices before the barrier and reads after it
    [GpuDeviceFunction]
    public static int SliceAcrossBarrier(Span<int> s)
    {
        s = s.Slice(1);
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuKernel]
    public static void SpanParameterAcrossBarrierKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        data[t] = t * 7;
        if (t == 0)
        {
            data[Threads] = 1000;
        }

        output[t] = SliceAcrossBarrier(data.AsSpan(t));
    }

    // A ref foreach variable kept across the barrier inside the loop body
    [GpuKernel]
    public static void RefForEachAcrossBarrierKernel(int[] data)
    {
        int t = ThreadIndex.X;
        foreach (ref int element in data.AsSpan(t * 2, 2))
        {
            Gpu.SyncThreads();
            element += t;
        }
    }

    // A pointer to a local of the thread, written through after the barrier
    [GpuKernel]
    public static unsafe void LocalAddressAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int value = t * 3;
        int* pointer = &value;
        Gpu.SyncThreads();
        *pointer += 1;
        output[t] = value + *pointer;
    }

    // A stackalloc block of the thread, written before the barrier and read after it
    [GpuKernel]
    public static unsafe void StackallocAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* block = stackalloc int[4];
        for (int i = 0; i < 4; i++)
        {
            block[i] = t + i;
        }

        Gpu.SyncThreads();
        output[t] = block[0] + block[1] + block[2] + block[3];
    }

    // A pointer into a ref struct that holds a span
    [GpuKernel]
    public static unsafe void RefStructAddressAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        LiftedSpanHolder holder = default;
        holder.X = t + 5;
        int* pointer = &holder.X;
        Gpu.SyncThreads();
        output[t] = *pointer;
    }

    // The fixed-size buffer of such a ref struct, which becomes a pointer to its first element without an &
    [GpuKernel]
    public static unsafe void RefStructBufferAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        LiftedSpanHolder holder = default;
        int* buffer = holder.B;
        buffer[1] = t + 5;
        Gpu.SyncThreads();
        output[t] = buffer[1];
    }

    // The state machine gives wrong values for the four forms below, or does not build them. The pointer that each
    // kernel holds keeps it on stacks, where they are right (StateMachineOnlyForm.HeldStackPointer)

    // #3266 (A SharedMemory<T> variable assigned another SharedMemory<T> names its old memory after the next barrier)
    [GpuKernel]
    public static unsafe void PointerWithReboundSharedMemoryKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int five = 5;
        int* pointer = &five;
        var first = new SharedMemory<int>(Threads);
        var second = new SharedMemory<int>(Threads);
        first[t] = 0;
        second[t] = t;
        Gpu.SyncThreads();
        first = second;
        Gpu.SyncThreads();
        output[t] = first[t] + *pointer;
    }

    [GpuDeviceFunction]
    public static ref int PickAfterBarrier(int[] data, int i)
    {
        Gpu.SyncThreads();
        return ref data[i];
    }

    [GpuDeviceFunction]
    public static ref int PassPicked(int[] data, int i) => ref PickAfterBarrier(data, i);

    // #3220 (A ref return of a call that reaches a barrier gives 0 on the managed CPU path)
    [GpuKernel]
    public static unsafe void PointerWithRefReturnKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        int five = 5;
        int* pointer = &five;
        int picked = PassPicked(data, t);
        output[t] = picked + *pointer;
    }

    // #3205 (A using declaration after a barrier in a loop or branch never calls Dispose)
    [GpuKernel]
    public static unsafe void PointerWithUsingInLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int five = 5;
        int* pointer = &five;
        output[t] = 0;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using var disposable = new LiftedDisposable { Lane = t, Out = output };
        }

        Gpu.SyncThreads();
        output[t] += t + *pointer;
    }

    [GpuDeviceFunction]
    public static LiftedConvertible ConvertibleAfterBarrier(int value)
    {
        Gpu.SyncThreads();
        LiftedConvertible result = default;
        result.Value = value;
        return result;
    }

    // #2872 (The implicit conversion of the result of a device function that waits at a barrier is lost)
    [GpuKernel]
    public static unsafe void PointerWithConvertedResultKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int five = 5;
        int* pointer = &five;
        int converted = ConvertibleAfterBarrier(t);
        output[t] = converted + *pointer;
    }
#endif
}
