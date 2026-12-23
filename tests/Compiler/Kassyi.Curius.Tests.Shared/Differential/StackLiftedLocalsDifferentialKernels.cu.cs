using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using System;
using Kassyi.ZeroAlloc.Linq;
#endif

namespace Kassyi.Curius.Tests.Shared.Differential;

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
public unsafe struct StackPointerHolder
{
    public int* Pointer;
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

    [GpuDeviceFunction]
    public static unsafe int* SamePointer(int* p) => p;

    // The address of a stackalloc block, kept across the barrier by something other than the pointer it was given to
    [GpuKernel]
    public static unsafe void StackAddressInCallAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* block = stackalloc int[2];
        block[0] = t * 3;
        block[1] = 1000;
        int* held = SamePointer(block);
        Gpu.SyncThreads();
        output[t] = held[0] + held[1];
    }

    [GpuKernel]
    public static unsafe void StackAddressInFieldAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* block = stackalloc int[2];
        block[0] = t * 3;
        block[1] = 1000;
        StackPointerHolder held = default;
        held.Pointer = block;
        Gpu.SyncThreads();
        output[t] = held.Pointer[0] + held.Pointer[1];
    }

    [GpuKernel]
    public static unsafe void StackAddressInIntegerAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* block = stackalloc int[2];
        block[0] = t * 3;
        block[1] = 1000;
        nint held = (nint)block;
        Gpu.SyncThreads();
        output[t] = ((int*)held)[0] + ((int*)held)[1];
    }

    [GpuKernel]
    public static unsafe void StackAddressInTupleAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* block = stackalloc int[2];
        block[0] = t * 3;
        block[1] = 1000;
        (nint Address, int Extra) held = ((nint)block, 0);
        Gpu.SyncThreads();
        output[t] = ((int*)held.Address)[0] + ((int*)held.Address)[1] + held.Extra;
    }

    [GpuKernel]
    public static unsafe void StackAddressInMemoryAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* block = stackalloc int[2];
        block[0] = t * 3;
        block[1] = 1000;
        int** slot = stackalloc int*[1];
        slot[0] = block;
        int* held = slot[0];
        Gpu.SyncThreads();
        output[t] = held[0] + held[1];
    }
#endif
}
