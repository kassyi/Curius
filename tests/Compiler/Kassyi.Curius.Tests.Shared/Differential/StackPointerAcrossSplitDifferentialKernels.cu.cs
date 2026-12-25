using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Differential;

public unsafe struct StackPointerHolder
{
    public int* P;
}

// A ref struct of values only, which the frame can keep as raw memory
public unsafe ref struct StackPointerValues
{
    public int X;
    public fixed int B[2];
}

// Values only, whose layout Curius does not compute: a field of a type of another assembly, and an automatic layout
[StructLayout(LayoutKind.Auto)]
public unsafe ref struct StackPointerAutoValues
{
    public byte First;
    public Float4 V;
    public int X;
}

// Values only, too large to keep in place in the frame
public unsafe ref struct StackPointerLargeValues
{
    public fixed int B[2000];
    public int X;
}

// Pointers to stackalloc blocks and locals that a thread keeps across a barrier, carried in ways that CURI0041 does not
// follow (a call, a field, an integer), so that the CPU state machine runs every kernel and keeps the memory in its
// frame: C# keeps it until the method returns, so each thread reads what it wrote. Every kernel writes t + 5 through the
// block and reads it back after the barrier. StackLiftedLocalsDifferentialKernels has the pointers that CURI0041 follows
public static unsafe partial class StackPointerAcrossSplitDifferentialKernels
{
    [GpuDeviceFunction]
    public static int* Same(int* p) => p;

    [GpuDeviceFunction]
    public static int** SameRows(int** p) => p;

    [GpuDeviceFunction]
    public static StackPointerHolder Wrap(int* p)
    {
        StackPointerHolder h = default;
        h.P = p;
        return h;
    }

    [GpuDeviceFunction]
    public static int ReadAfterBarrier(int* p)
    {
        Gpu.SyncThreads();
        return *p;
    }

    [GpuDeviceFunction]
    public static int ZeroAfterBarrier()
    {
        Gpu.SyncThreads();
        return 0;
    }

    [GpuDeviceFunction]
    public static bool TrySet(int value, out int target)
    {
        target = value;
        return true;
    }

    [GpuDeviceFunction]
    public static int SetAfterBarrier(int value, out int target)
    {
        Gpu.SyncThreads();
        target = value;
        return 1;
    }

    [GpuDeviceFunction]
    public static void MakeSpan(int* p, out Span<int> span) => span = new Span<int>(p, 2);

    // A block of the callee, which must not share memory with the block of a caller or of another call
    [GpuDeviceFunction]
    public static int KeepInCallee(int v)
    {
        int* s = stackalloc int[2];
        int* p = Same(s);
        p[1] = v;
        Gpu.SyncThreads();
        return p[1] + p[0];
    }

    // The frame of the caller holds the frame of this function once for every call
    [GpuDeviceFunction]
    public static int KeepLargeBlock(int v)
    {
        int* s = stackalloc int[1000];
        int* p = Same(s + 999);
        *p = v;
        Gpu.SyncThreads();
        return *p;
    }

    [GpuKernel]
    public static void LocalAddressKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int v = t + 4;
        int* p = Same(&v);
        Gpu.SyncThreads();
        *p += 1;
        o[t] = v;
    }

    [GpuKernel]
    public static void ReturnedPointerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = t + 5;
        int* p = Same(s);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    // The address goes through an integer that is rounded down to 16 bytes
    [GpuKernel]
    public static void AlignedPointerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* raw = stackalloc int[8];
        nint end = (nint)raw + 15;
        int* p = (int*)(end - (end & 15));
        p[0] = t + 5;
        Gpu.SyncThreads();
        o[t] = p[0];
    }

    [GpuKernel]
    public static void PointerInStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[1] = t + 5;
        StackPointerHolder h = Wrap(s);
        Gpu.SyncThreads();
        o[t] = h.P[1];
    }

    [GpuKernel]
    public static void PointerInStackBlockKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = t + 5;
        int** rows = stackalloc int*[2];
        rows[1] = s;
        int** kept = SameRows(rows);
        Gpu.SyncThreads();
        o[t] = *kept[1];
    }

    [GpuKernel]
    public static void ArgumentOfSuspendingCallKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = t + 5;
        o[t] = ReadAfterBarrier(Same(s));
    }

    // The receiver is read before the index, whose call suspends
    [GpuKernel]
    public static void ReceiverBeforeSuspendingIndexKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = t + 5;
        int* p = Same(s);
        o[t] = Same(p)[ZeroAfterBarrier()];
    }

    // C# zeroes the block each time the declaration runs, also when the last iteration wrote it
    [GpuKernel]
    public static void DeclaredInLoopKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            int* s = stackalloc int[2];
            int* p = Same(s);
            sum += p[1];
            p[1] = 50;
            Gpu.SyncThreads();
            sum += i == 2 ? p[1] : 0;
        }

        o[t] = sum - 45 + t;
    }

    [GpuKernel]
    public static void WrittenInEveryStateKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[3];
        int* p = Same(s);
        for (int i = 0; i < 3; i++)
        {
            p[i] = i == 1 ? t + 5 : 0;
            Gpu.SyncThreads();
        }

        o[t] = p[0] + p[1] + p[2];
    }

    // Blocks of 1-byte and 8-byte elements side by side: an 8-byte element stays aligned
    [GpuKernel]
    public static void MixedElementSizesKernel(int[] o)
    {
        int t = ThreadIndex.X;
        byte* b = stackalloc byte[3];
        double* d = stackalloc double[2];
        byte* c = stackalloc byte[1];
        long* l = stackalloc long[2];
        b[2] = 1;
        c[0] = 1;
        d[1] = 3;
        l[1] = t;
        nint bytes = (nint)b;
        nint doubles = (nint)d;
        nint oneByte = (nint)c;
        nint longs = (nint)l;
        int misaligned = (int)((doubles & 7) + (longs & 7));
        Gpu.SyncThreads();
        o[t] = (int)(((double*)doubles)[1] + ((long*)longs)[1]) + ((byte*)bytes)[2] + ((byte*)oneByte)[0] +
               (misaligned * 1000);
    }

    [GpuKernel]
    public static void BlockOfCalleeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[1] = t;
        int* p = Same(s);
        int a = KeepInCallee(2);
        int b = KeepInCallee(3);
        o[t] = p[1] + p[0] + a + b;
    }

    [GpuKernel]
    public static void LambdaCaptureKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = t + 5;
        int* p = Same(s);
        Func<int> read = () => p[0];
        Gpu.SyncThreads();
        o[t] = read();
    }

    [GpuKernel]
    public static void OutVariableKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* p = null;
        if (TrySet(t + 4, out int v))
        {
            p = Same(&v);
        }

        Gpu.SyncThreads();
        *p += 1;
        o[t] = v;
    }

    // Each iteration declares the variable of the condition again
    [GpuKernel]
    public static void OutVariableOfLoopKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int i = 0;
        int sum = 0;
        while (TrySet(i, out int x) && x < 3)
        {
            int* p = Same(&x);
            Gpu.SyncThreads();
            sum += *p;
            i++;
        }

        while (TrySet(i, out int x) && x < 5)
        {
            int* p = Same(&x);
            Gpu.SyncThreads();
            sum += *p;
            i++;
        }

        o[t] = sum - 5 + t;
    }

    // Neither loop holds a barrier, and both variables have one name
    [GpuKernel]
    public static void OutVariablesOfOneNameKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int i = 0;
        while (TrySet(i, out int x) && x < 2)
        {
            i++;
        }

        while (TrySet(i, out int x) && x < 5)
        {
            i++;
        }

        int* p = Same(&i);
        Gpu.SyncThreads();
        o[t] = *p + t;
    }

    // Only the end of the outer loop follows the two variables, so no barrier moves them into the frame
    [GpuKernel]
    public static void OutVariablesAfterBarrierKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int i = 0;
        for (int k = 0; k < 2; k++)
        {
            Gpu.SyncThreads();
            while (TrySet(i, out int x) && x < (2 * k) + 2)
            {
                i++;
            }

            while (TrySet(i, out int x) && x < (2 * k) + 3)
            {
                i++;
            }
        }

        o[t] = i + t;
    }

    // The last split point is the call that declares the variable
    [GpuKernel]
    public static void OutVariableOfSuspendingCallKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int one = SetAfterBarrier(t + 4, out int v);
        int* p = Same(&v);
        o[t] = *p + one;
    }

    // A ref struct cannot be a field of the frame, and nothing reads this one after the barrier
    [GpuKernel]
    public static void OutSpanKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[1] = t + 5;
        MakeSpan(s, out Span<int> span);
        int value = span[1];
        Gpu.SyncThreads();
        o[t] = value;
    }

    // The frame keeps the block of s beside a local named s_block: the names the compiler gives to the block must not
    // be ones that a local can have
    [GpuKernel]
    public static void NameOfAnotherBlockKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[1];
#pragma warning disable IDE1006 // The name of the other block is the point of the test
        int* s_block = stackalloc int[1];
        s[0] = 5;
        s_block[0] = t;
        int* p = Same(s);
        int* q = Same(s_block);
#pragma warning restore IDE1006
        Gpu.SyncThreads();
        o[t] = *p + *q;
    }

    // A block larger than the CLR lets a frame in an array be (64 KB)
    [GpuKernel]
    public static void LargeBlockKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[20000];
        s[19999] = t + 5;
        int* p = Same(s + 19999);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    // Two blocks that do not both fit in the bytes that a frame keeps in place: one is in the frame, one outside it
    [GpuKernel]
    public static void TwoMediumBlocksKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* a = stackalloc int[800];
        int* b = stackalloc int[800];
        a[799] = t;
        b[799] = 5;
        int* p = Same(a + 799);
        int* q = Same(b + 799);
        Gpu.SyncThreads();
        o[t] = *p + *q;
    }

    [GpuKernel]
    public static void RefStructFieldKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerValues r = default;
        r.X = t + 5;
        int* p = Same(&r.X);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void RefStructBufferElementKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerValues r = default;
        r.B[1] = t + 5;
        int* p = Same(&r.B[1]);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void RefStructWholeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerValues r = default;
        nint address = (nint)(&r);
        ((StackPointerValues*)address)->X = t + 5;
        Gpu.SyncThreads();
        o[t] = ((StackPointerValues*)address)->X;
    }

    [GpuKernel]
    public static void RefStructInLoopKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int value = 0;
        for (int i = 0; i < 2; i++)
        {
            StackPointerValues r = default;
            r.X = t + 4 + i;
            int* p = Same(&r.X);
            Gpu.SyncThreads();
            value = *p;
        }

        o[t] = value;
    }

    [GpuKernel]
    public static void RefStructBufferPointerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerValues r = default;
        int* p = r.B;
        p[1] = t + 5;
        Gpu.SyncThreads();
        o[t] = p[1];
    }

    [GpuDeviceFunction]
    public static void SetValues(int v, out StackPointerValues r)
    {
        r = default;
        r.X = v;
    }

    [GpuKernel]
    public static void OutRefStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        SetValues(t + 5, out StackPointerValues r);
        int* p = Same(&r.X);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void OutRefStructInLoopKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int sum = 0;
        for (int i = 0; i < 2; i++)
        {
            SetValues(t + i, out var r);
            int* p = Same(&r.X);
            Gpu.SyncThreads();
            sum += *p;
        }

        o[t] = sum - t + 4;
    }

    [GpuKernel]
    public static void DeconstructedVariablesKernel(int[] o)
    {
        int t = ThreadIndex.X;
        var (a, (_, b)) = (t, (9, 2));
        (int c, int d) = (1, 2);
        int* p = Same(&a);
        int* q = Same(&b);
        int* r = Same(&c);
        int* s = Same(&d);
        Gpu.SyncThreads();
        o[t] = *p + *q + *r + *s;
    }

    [GpuKernel]
    public static void PatternVariableKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int? first = t;
        int? second = 5;
        int* p = null;
        if (first is int v)
        {
            p = Same(&v);
        }

        if (second is not int w)
        {
            return;
        }

        int* q = Same(&w);
        Gpu.SyncThreads();
        o[t] = *p + *q;
    }

    [GpuKernel]
    public static void UnsafeCallerOfSafeCalleeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = t;
        int* p = Same(s);
        int a = StackPointerSafeCallerDifferentialKernels.WaitTwice(1);
        int b = LibPointerFrame.Wait(1);
        o[t] = *p + a + b;
    }

    [GpuKernel]
    public static void LargeBlockOfManyCallsKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int sum = 0;
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        sum += KeepLargeBlock(1);
        o[t] = sum - 12 + t;
    }

    [GpuKernel]
    public static void KeywordRefStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerValues @event = default;
        @event.X = t + 4;
        int* p = Same(&@event.X);
        Gpu.SyncThreads();
        *p += 1;
        o[t] = *p;
    }

    [GpuKernel]
    public static void LargeBlockOfPointersKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int v = t + 5;
        int** s = stackalloc int*[600];
        s[599] = &v;
        int** p = SameRows(s + 599);
        Gpu.SyncThreads();
        o[t] = **p;
    }

    [GpuKernel]
    public static void BlockOfRefStructsKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerValues* s = stackalloc StackPointerValues[2];
        s[1].X = t + 5;
        int* p = Same(&s[1].X);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void RefStructOfUnknownLayoutKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerAutoValues r = default;
        r.V.W = 1;
        r.X = t + 4;
        int* p = Same(&r.X);
        int* w = Same((int*)&r.V.W);
        Gpu.SyncThreads();
        o[t] = *p + (int)*(float*)w;
    }

    [GpuKernel]
    public static void LargeRefStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackPointerLargeValues r = default;
        r.X = t + 4;
        r.B[1999] = 1;
        int* p = Same(&r.X);
        int* q = Same(r.B);
        Gpu.SyncThreads();
        o[t] = *p + q[1999];
    }
}

// Not an unsafe class: its methods hold the frame of an unsafe callee without a pointer to it
public static partial class StackPointerSafeCallerDifferentialKernels
{
    [GpuDeviceFunction]
    public static int WaitTwice(int v)
    {
        Gpu.SyncThreads();
        v++;
        Gpu.SyncThreads();
        return v + 1;
    }

    [GpuDeviceFunction]
    public static int Relay(int v)
    {
        int r = StackPointerAcrossSplitDifferentialKernels.KeepInCallee(v);
        Gpu.SyncThreads();
        return r;
    }

    [GpuKernel]
    public static void SafeCallerOfUnsafeCalleeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int a = StackPointerAcrossSplitDifferentialKernels.KeepInCallee(t);
        int b = Relay(1);
        o[t] = a + b + LibPointerFrame.KeepBlock(3);
    }
}
