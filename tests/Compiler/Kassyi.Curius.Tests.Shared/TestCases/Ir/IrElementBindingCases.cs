using System;
using Kassyi.Curius.Core;

namespace IrElementBindingCases;

public partial struct Pair
{
    public int X;

    [GpuDeviceFunction]
    public void Add(int v)
    {
        X += v;
    }
}

public ref struct Holder
{
    public Span<int> S;
}

public ref struct Outer
{
    public Holder Inner;
}

// A ref struct whose indexer is a get / set accessor pair (it returns no reference) that logs each call
public ref partial struct LoggedWrap
{
    public Span<int> S;
    public Span<int> Log;

    public int this[int i]
    {
        [GpuDeviceFunction]
        get
        {
            Log[0] = Log[0] * 10 + 1;
            return S[i];
        }

        [GpuDeviceFunction]
        set
        {
            Log[0] = Log[0] * 10 + 2;
            S[i] = value;
        }
    }
}

// A location selected before a split: a span element, a ref local and the forms next to them. Each kernel ends with
// the statement the test plans; the value of most of them assigns the span (or rebinds the ref local) the location is
// selected from
public static class Cases
{
    public const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static void TakeRef(ref int r, int v)
    {
        r = v;
    }

    [GpuDeviceFunction]
    public static void TakeIn(in int r, int v, int[] result)
    {
        result[ThreadIndex.X] = r * 100 + v;
    }

    [GpuDeviceFunction]
    public static int Suspend(int x)
    {
        Gpu.SyncThreads();
        return x;
    }

    [GpuKernel]
    public static void SpanLocal(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanLocalCompound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] += (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefSpanLocalVariableWritten(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> rv = ref v;
        rv[0] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefSpanLocalRebound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> w = log.AsSpan(t, 1);
        ref Span<int> rv = ref v;
        rv[0] = (rv = ref w).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefStructField(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Holder h = default;
        h.S = result.AsSpan(t, 1);
        h.S[0] = (h.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void Alias(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> a = ref v;
        v[0] = (a = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void Slice(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v.Slice(0, 1)[0] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void Array(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int[] a = result;
        a[t] = (a = log).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void ArrayCompound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int[] a = result;
        a[t] += (a = log).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void StructLocalField(int[] result)
    {
        int t = ThreadIndex.X;
        Pair p = default;
        p.X = (p = new Pair { X = 10 }).X + Warp.ShuffleSync(Full, 5, 0);
        result[t] = p.X;
    }

    [GpuKernel]
    public static void RefLocalRebound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        ref int r = ref result[t];
        r = (r = ref log[t]) + Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalReboundCompound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        ref int r = ref result[t];
        r += (r = ref log[t]) + Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParameterRebound(ref int p, int[] log, int t)
    {
        p = (p = ref log[t]) + Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalNotRebound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        ref int r = ref result[t];
        r = log[t] + Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void OtherRefLocalRebound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        ref int r = ref result[t];
        ref int q = ref result[t];
        r = (q = ref log[t]) + Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanElementRefArgument(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        TakeRef(ref v[0], (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0));
    }

    [GpuKernel]
    public static void SpanElementField(Pair[] log, Pair[] result)
    {
        int t = ThreadIndex.X;
        Span<Pair> v = result.AsSpan(t, 1);
        v[0].X = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanElementReceiver(Pair[] log, Pair[] result)
    {
        int t = ThreadIndex.X;
        Span<Pair> v = result.AsSpan(t, 1);
        v[0].Add((v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0));
    }

    [GpuKernel]
    public static void SplitInIndexAndValue(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[Warp.ShuffleSync(Full, 0, 0)] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void ReadOnlySpanInArgument(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        ReadOnlySpan<int> v = result.AsSpan(t, 1);
        TakeIn(in v[0], (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0), result);
    }

    [GpuKernel]
    public static void NonRefIndexerSetter(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        LoggedWrap w = default;
        w.Log = log.AsSpan(t, 1);
        w.S = result.AsSpan(t, 1);
        w[0] = (w.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void IncrementSplitInIndex(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[Warp.ShuffleSync(Full, 0, 0)]++;
    }

    [GpuDeviceFunction]
    public static void RefSpanParameter(ref Span<int> v, int[] log, int t)
    {
        v[0] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalToElementFirst(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        ref int e = ref v[0];
        e = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void PlainSpanTarget(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void IndexVariableWritten(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        int i = 0;
        v[i] = (i = 0) + Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void FieldThroughRefLocal(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Holder h = default;
        h.S = result.AsSpan(t, 1);
        ref Holder rh = ref h;
        rh.S[0] = (h.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void NestedField(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Outer o = default;
        o.Inner.S = result.AsSpan(t, 1);
        o.Inner.S[0] = (o = default).Inner.S.Length + (o.Inner.S = log.AsSpan(t, 1)).Length *
            Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void FieldCompound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Holder h = default;
        h.S = result.AsSpan(t, 1);
        h.S[0] += (h.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SliceCompound(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v.Slice(0, 1)[0] += (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanFromStackalloc(int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> a = stackalloc int[1];
        Span<int> b = stackalloc int[1];
        a[0] = 0;
        b[0] = 0;
        Span<int> v = a;
        v[0] = (v = b).Length * Warp.ShuffleSync(Full, 5, 0);
        result[t] = a[0] * 100 + b[0];
    }

    [GpuKernel]
    public static void ValueReadsElementFirst(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] = v[0] + (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SuspendingValue(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] = (v = log.AsSpan(t, 1)).Length * Suspend(5);
    }
}
