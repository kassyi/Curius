using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using System;
using Kassyi.ZeroAlloc.Linq;
#endif

namespace Kassyi.Curius.Tests.Shared.Differential;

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

    // A by-reference parameter that the device function binds to another variable before the barrier and writes after it
    [GpuDeviceFunction]
    public static int BindAcrossBarrier(ref int x, ref int y)
    {
        x = ref y;
        Gpu.SyncThreads();
        x += 2;
        return x;
    }

    [GpuKernel]
    public static void RefParameterAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int bound = BindAcrossBarrier(ref a, ref b);
        output[t] = (bound * 10000) + (a * 100) + b;
    }

    // The by-reference parameter x is bound in the same statement as a call that suspends, in an operand that C# evaluates
    // before the call, and used after it
    [GpuDeviceFunction]
    private static int Suspend(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Join(int first, int second) => (first * 100) + second;

    // Bound in the index of the element that receives the value
    [GpuDeviceFunction]
    private static int BindInElementTarget(ref RefParameterPair x, ref RefParameterPair y, int[] values)
    {
        values[(x = ref y).X] = Suspend(5);
        return x.Y;
    }

    [GpuKernel]
    public static void BindInElementTargetKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 64, Y = 65 };
        var b = new RefParameterPair { X = t, Y = t + Threads };
        output[t] = BindInElementTarget(ref a, ref b, data);
    }

    // The same in a checked block, which the state machine takes apart
    [GpuDeviceFunction]
    private static int BindInCheckedBlock(ref RefParameterPair x, ref RefParameterPair y, int[] values)
    {
        checked
        {
            values[(x = ref y).X] = Suspend(5) + x.Y;
            return x.Y + 1;
        }
    }

    [GpuKernel]
    public static void BindInCheckedBlockKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 64, Y = 65 };
        var b = new RefParameterPair { X = t, Y = t + Threads };
        output[t] = BindInCheckedBlock(ref a, ref b, data);
    }

    // Bound in the first target of a deconstruction
    [GpuDeviceFunction]
    private static int BindInDeconstructedTarget(ref RefParameterPair x, ref RefParameterPair y, int[] values)
    {
        (values[(x = ref y).X], values[y.Y]) = (Suspend(5), 2);
        return x.Y;
    }

    [GpuKernel]
    public static void BindInDeconstructedTargetKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 64, Y = 65 };
        var b = new RefParameterPair { X = t, Y = t + Threads };
        output[t] = BindInDeconstructedTarget(ref a, ref b, data);
    }

    // Bound in the index of the element that a compound assignment changes
    [GpuDeviceFunction]
    private static int BindInCompoundTarget(ref RefParameterPair x, ref RefParameterPair y, int[] values)
    {
        values[(x = ref y).X] += Suspend(5);
        return x.Y;
    }

    [GpuKernel]
    public static void BindInCompoundTargetKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 64, Y = 65 };
        var b = new RefParameterPair { X = t, Y = t + Threads };
        output[t] = BindInCompoundTarget(ref a, ref b, data);
    }

    // Bound in the argument in front of the one that suspends
    [GpuDeviceFunction]
    private static int BindInEarlierArgument(ref RefParameterPair x, ref RefParameterPair y, int[] values)
    {
        int joined = Join((x = ref y).X, Suspend(2));
        return joined + x.Y;
    }

    [GpuKernel]
    public static void BindInEarlierArgumentKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 64, Y = 65 };
        var b = new RefParameterPair { X = t, Y = t + Threads };
        output[t] = BindInEarlierArgument(ref a, ref b, data);
    }

    // Bound in the target, used by the operand after the call
    [GpuDeviceFunction]
    private static int BindInOperandAfterCall(ref RefParameterPair x, ref RefParameterPair y, int[] values)
    {
        values[(x = ref y).X] = Suspend(5) + x.Y;
        return 0;
    }

    [GpuKernel]
    public static void BindInOperandAfterCallKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 64, Y = 65 };
        var b = new RefParameterPair { X = t, Y = t + Threads };
        output[t] = BindInOperandAfterCall(ref a, ref b, data);
    }

    // Bound in the target, used by the argument after the call
    [GpuDeviceFunction]
    private static int BindInArgumentAfterCall(ref RefParameterPair x, ref RefParameterPair y, int[] values)
    {
        values[(x = ref y).X] = Join(Suspend(5), x.Y);
        return 0;
    }

    [GpuKernel]
    public static void BindInArgumentAfterCallKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 64, Y = 65 };
        var b = new RefParameterPair { X = t, Y = t + Threads };
        output[t] = BindInArgumentAfterCall(ref a, ref b, data);
    }

    // The same for a span parameter that is sliced in the index of the target
    [GpuDeviceFunction]
    private static int SliceInElementTarget(Span<int> s, int[] values)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        return s[0];
    }

    [GpuKernel]
    public static void SliceInElementTargetKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        data[t * 2] = 1;
        data[(t * 2) + 1] = (Threads * 2) + t;
        output[t] = SliceInElementTarget(data.AsSpan(t * 2, 2), data);
    }

    // The state machine splits where the lanes meet again after the if, for Warp.ActiveMask()
    [GpuDeviceFunction]
    private static int BindAfterActiveMask(ref int x, ref int y, bool bind)
    {
        uint seen = 1u;
        if (bind)
        {
            seen = Warp.ActiveMask();
            x = ref y;
        }

        return seen == 0u ? -1 : x;
    }

    [GpuKernel]
    public static void BindAfterActiveMaskKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int a = 100;
        int b = t;
        output[t] = BindAfterActiveMask(ref a, ref b, t % 2 == 0);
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
#endif
}
