using System;
using Kassyi.Curius.Core;

namespace FrameCases;

public static partial class FrameKernels
{
    [GpuKernel]
    public static void SlotsKernel(int[] a, int n)
    {
        int tid = ThreadIndex.X;
        n += tid;
        Span<int> s = stackalloc int[3];
        s[0] = n;
        int kept = s[0] + 1;
        Gpu.SyncThreads();
        a[tid] = kept + n;
    }

    [GpuKernel]
    public static unsafe void PointerKernel(int[] a)
    {
        int tid = ThreadIndex.X;
        int* p = stackalloc int[2];
        p[0] = tid;
        int kept = p[0];
        Gpu.SyncThreads();
        a[tid] = kept;
    }

    // Each section is a state, and the second one reads the variables of the first through the pointers only
    [GpuKernel]
    public static unsafe void SectionsKernel(int[] a, int n)
    {
        int tid = ThreadIndex.X;
        int* p = null;
        int* q = null;
        int* r = null;
        int* s = null;
        int* u = null;
        int* v = null;
        Func<int> read = null;
        switch (n)
        {
            case 1:
                Gpu.SyncThreads();
                int address = tid;
                p = &address;
                int byReference = tid;
                q = AddressOf(ref byReference);
                Pair field = default;
                r = &field.Second;
                int captured = tid;
                read = () => captured;
                Set(tid, out int byOut);
                s = &byOut;
                Elements converted = default;
                u = PointerTo(converted);
                Elements sliced = default;
                v = PointerTo(sliced[1..]);
                Elements elements = default;
                elements[1] = tid;
                int inside = tid + 1;
                *p += inside + elements[1];
                goto case 2;
            case 2:
                a[tid] = *p + *q + *r + *s + *u + *v + read();
                break;
            default:
                break;
        }
    }

    [GpuDeviceFunction]
    public static unsafe int* AddressOf(ref int value)
    {
        fixed (int* p = &value)
        {
            return p;
        }
    }

    [GpuDeviceFunction]
    public static unsafe int* PointerTo(Span<int> span)
    {
        fixed (int* p = span)
        {
            return p;
        }
    }

    [GpuDeviceFunction]
    public static void Set(int value, out int target) => target = value;

    [System.Runtime.CompilerServices.InlineArray(4)]
    public struct Elements
    {
        private int _first;
    }

    public struct Pair
    {
        public int First;
        public int Second;
    }

    [GpuKernel]
    public static void SharedKernel(int[] a)
    {
        int tid = ThreadIndex.X;
        var shared = new SharedMemory<int>(32);
        shared[tid] = a[tid];
        Gpu.SyncThreads();
        a[tid] = shared[31 - tid];
    }

    [GpuKernel]
    public static void CallerKernel(int[] a)
    {
        int tid = ThreadIndex.X;
        int x = Step(a, tid);
        a[tid] = x + Warp.ShuffleDownSync(0xFFFFFFFFu, x, 1u);
    }

    [GpuDeviceFunction]
    private static int Total(ReadOnlySpan<int> values) => values[0] + values[1];

    [GpuDeviceFunction]
    private static int Step(int[] a, int tid)
    {
        int before = a[tid];
        Gpu.SyncThreads();
        return before + 1;
    }

    [GpuKernel]
    public static void StorageKernel(int[] a)
    {
        int tid = ThreadIndex.X;
        int[] arr = [tid, 1];
        Gpu.SyncThreads();
        a[tid] = arr[0] + arr[1];
    }

    [GpuKernel]
    public static void NestedBodyKernel(int[] a)
    {
        int tid = ThreadIndex.X;
        int Make(int x)
        {
            return Total([x, 2]);
        }

        int kept = Make(tid);
        Gpu.SyncThreads();
        a[tid] = kept;
    }
}
