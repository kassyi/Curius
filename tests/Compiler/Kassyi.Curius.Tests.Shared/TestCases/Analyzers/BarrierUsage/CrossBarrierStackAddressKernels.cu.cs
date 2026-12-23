using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

// A line that ends with "// held" declares a variable that holds the address of a stackalloc block at a barrier. The
// test compares those lines with the reports of CURI0041; the kernels after them hold no such address there
public unsafe struct PointerHolder
{
    public int* Pointer;
}

public struct OuterHolder
{
    public PointerHolder Inner;
}

public struct WideValue
{
    public ulong Low;
    public ulong High;
}

public unsafe partial struct ConstructedHolder
{
    public int* Pointer;

    public ConstructedHolder(int* pointer)
    {
        Pointer = pointer;
    }

    public readonly nint Address
    {
        [GpuDeviceFunction]
        get => (nint)Pointer;
    }

    [GpuDeviceFunction]
    public void Put(int* pointer)
    {
        Pointer = pointer;
    }
}

public unsafe struct AddressHolder
{
    public nint Address;

    public AddressHolder(int* pointer)
    {
        Address = (nint)pointer;
    }
}

[SkipSnapshotConsistency("Analyzer case")]
public static unsafe partial class CrossBarrierStackAddressKernels
{
    [GpuDeviceFunction]
    public static int* Same(int* p) => p;

    [GpuDeviceFunction]
    public static long ToInteger(int* p) => (long)Same(p);

    [GpuDeviceFunction]
    public static long Sum(int* p) => (long)p[0] + p[1];

    [GpuDeviceFunction]
    public static WideValue ToWide(int* p) => new WideValue { Low = (ulong)p[0] };

    [GpuDeviceFunction]
    public static PointerHolder Wrap(int* p)
    {
        PointerHolder h = default;
        h.Pointer = p;
        return h;
    }

    [GpuDeviceFunction]
    public static void Store(int* p, out int* q)
    {
        q = p;
    }

    [GpuDeviceFunction]
    public static int WaitAndRead(PointerHolder h)
    {
        Gpu.SyncThreads();
        return *h.Pointer;
    }

    [GpuKernel]
    public static void CallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = Same(s); // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void LocalFunctionKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        static int* Self(int* a) => a;
        int* p = Self(s); // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void UncheckedKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = unchecked(s + 0); // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void CompoundValueKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* q = s;
        int* p = q += 0; // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void MaskedAddressKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = (int*)((nuint)s & ~(nuint)0); // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void NativeIntegerKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        nint a = (nint)s; // held
        Gpu.SyncThreads();
        o[t] = *(int*)a;
    }

    [GpuKernel]
    public static void LongIntegerKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        long a = (long)s; // held
        Gpu.SyncThreads();
        o[t] = *(int*)a;
    }

    [GpuKernel]
    public static void IntegerFromCallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        long a = ToInteger(s); // held
        Gpu.SyncThreads();
        o[t] = *(int*)a;
    }

    [GpuKernel]
    public static void IntegerFromConstructorKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        AddressHolder a = new AddressHolder(s); // held
        Gpu.SyncThreads();
        o[t] = *(int*)a.Address;
    }

    [GpuKernel]
    public static void IntegerFromPropertyKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        ConstructedHolder h = new ConstructedHolder(s);
        nint a = h.Address; // held
        Gpu.SyncThreads();
        o[t] = *(int*)a;
    }

    [GpuKernel]
    public static void PointerElementKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int** pp = stackalloc int*[1];
        pp[0] = s;
        int* p = pp[0]; // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void ThroughPointerKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = null; // held
        int** pp = &p;
        *pp = s;
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void RefLocalKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = null; // held
        ref int* r = ref p;
        r = s;
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void RefTargetKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        ref int r = ref s[0];
        int* p = &r; // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void OutArgumentKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        Store(s, out int* p); // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void FieldKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = default; // held
        h.Pointer = s;
        Gpu.SyncThreads();
        o[t] = *h.Pointer;
    }

    [GpuKernel]
    public static void InitializerKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = new PointerHolder { Pointer = s }; // held
        Gpu.SyncThreads();
        o[t] = *h.Pointer;
    }

    [GpuKernel]
    public static void FieldCopyKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = default;
        h.Pointer = s;
        PointerHolder k = h; // held
        Gpu.SyncThreads();
        o[t] = *k.Pointer;
    }

    [GpuKernel]
    public static void NestedFieldKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        OuterHolder h = default; // held
        h.Inner.Pointer = s;
        Gpu.SyncThreads();
        o[t] = *h.Inner.Pointer;
    }

    [GpuKernel]
    public static void FieldReadKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = default;
        h.Pointer = s;
        int* p = h.Pointer; // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void SetterKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        ConstructedHolder h = default; // held
        h.Put(s);
        Gpu.SyncThreads();
        o[t] = *h.Pointer;
    }

    [GpuKernel]
    public static void StructResultKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = Wrap(s); // held
        Gpu.SyncThreads();
        o[t] = *h.Pointer;
    }

    [GpuKernel]
    public static void SpanElementKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        Span<PointerHolder> x = stackalloc PointerHolder[1];
        x[0].Pointer = s;
        PointerHolder h = x[0]; // held
        Gpu.SyncThreads();
        o[t] = *h.Pointer;
    }

    [GpuKernel]
    public static void TupleFieldKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        (nint A, int B) h = ((nint)s, 1); // held
        Gpu.SyncThreads();
        o[t] = *(int*)h.A;
    }

    [GpuKernel]
    public static void DeconstructionKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        (nint a, int b) = ((nint)s, 1); // held
        Gpu.SyncThreads();
        o[t] = *(int*)a + b;
    }

    [GpuKernel]
    public static void ConditionalCallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = n > 0 ? Same(s) : null; // held
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void SuspendingCalleeKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = default; // held
        h.Pointer = s;
        o[t] = WaitAndRead(h);
    }

    [GpuKernel]
    public static void OutsideCallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* p = Same(g + t);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void OutsideFieldKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        PointerHolder h = default;
        h.Pointer = g + t;
        Gpu.SyncThreads();
        o[t] = *h.Pointer;
    }

    [GpuKernel]
    public static void OutsideIntegerKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        nint a = (nint)(g + t);
        Gpu.SyncThreads();
        o[t] = *(int*)a;
    }

    [GpuKernel]
    public static void OutsideBesideBlockKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = default;
        h.Pointer = g + t;
        o[t] = s[0];
        Gpu.SyncThreads();
        o[t] += *h.Pointer;
    }

    [GpuKernel]
    public static void DeadCallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = Same(s);
        int r = *p;
        Gpu.SyncThreads();
        o[t] = r;
    }

    [GpuKernel]
    public static void DeadFieldKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        PointerHolder h = default;
        h.Pointer = s;
        int r = *h.Pointer;
        Gpu.SyncThreads();
        o[t] = r;
    }

    [GpuKernel]
    public static void ValueFromCallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        long r = Sum(s);
        Gpu.SyncThreads();
        o[t] = (int)r;
    }

    [GpuKernel]
    public static void OffsetFromCallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* p = g + Sum(s);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void WideValueFromCallKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        WideValue r = ToWide(s);
        Gpu.SyncThreads();
        o[t] = (int)r.Low;
    }

    [GpuKernel]
    public static void DistanceKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        int* q = s + 1;
        long d = q - s;
        nint e = (nint)q - (nint)s;
        Gpu.SyncThreads();
        o[t] = (int)(d + e);
    }

    [GpuKernel]
    public static void LoadedValueKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        long v = *s;
        Gpu.SyncThreads();
        o[t] = (int)v;
    }

    [GpuKernel]
    public static void AddressOfFrameLocalInFieldKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int v = n + t;
        PointerHolder h = default;
        h.Pointer = &v;
        Gpu.SyncThreads();
        o[t] = *h.Pointer;
    }

    [GpuKernel]
    public static void CallOfFrameLocalKernel(int[] o, int* g, int n)
    {
        int t = ThreadIndex.X;
        int v = n + t;
        int* p = Same(&v);
        Gpu.SyncThreads();
        o[t] = *p;
    }

    [GpuKernel]
    public static void ParameterAssignedKernel(int[] o, int* g /* held */, int n)
    {
        int t = ThreadIndex.X;
        int* s = stackalloc int[2];
        s[0] = n + t;
        g = s;
        Gpu.SyncThreads();
        o[t] = *g;
    }
}
