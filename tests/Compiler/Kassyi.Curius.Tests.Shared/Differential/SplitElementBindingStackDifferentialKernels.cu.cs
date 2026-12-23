using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using System;
#endif

namespace Kassyi.Curius.Tests.Shared.Differential;

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
/// <summary>A ref struct with a span field, the receiver of the element a statement stores to.</summary>
public ref struct ElementBindingHolder
{
    public Span<int> S;
}

/// <summary>
/// A ref struct whose indexer is a get / set accessor pair (it returns no reference); each accessor appends a digit to
/// the log (1 for the getter, 2 for the setter).
/// </summary>
public ref partial struct ElementBindingLoggedWrap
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

#endif
/// <summary>
/// Kernels whose statement selects a span element before a split point while an operand after it assigns the span
/// (the variable, a field that holds it, or the span a ref local refers to): C# calls the span indexer where it selects
/// the element and stores through the reference it returned, so the element of the result is written and the log stays
/// untouched. The state machine cannot keep a span in its frame, so these kernels are built only with both CPU paths on
/// stacks. Every kernel reads <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack
/// models, and every thread works on its own element.
/// </summary>
[SkipSnapshotConsistency("Built only where the kernels run on CPU stacks; the state machine would reject it")]
public static partial class SplitElementBindingStackDifferentialKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    public const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static void TakeRef(ref int r, int v)
    {
        r = v;
    }

    [GpuKernel]
    public static void SpanLocalKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanLocalCompoundKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] += (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefSpanLocalVariableWrittenKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> rv = ref v;
        rv[0] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefStructFieldKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        ElementBindingHolder h = default;
        h.S = result.AsSpan(t, 1);
        h.S[0] = (h.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void FieldCompoundKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        ElementBindingHolder h = default;
        h.S = result.AsSpan(t, 1);
        h.S[0] += (h.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void FieldThroughRefLocalKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        ElementBindingHolder h = default;
        h.S = result.AsSpan(t, 1);
        ref ElementBindingHolder rh = ref h;
        rh.S[0] = (h.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void AliasKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> a = ref v;
        v[0] = (a = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanElementRefArgumentKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        TakeRef(ref v[0], (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0));
    }

    [GpuKernel]
    public static void SplitInIndexAndValueKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[Warp.ShuffleSync(Full, 0, 0)] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void ValueReadsElementFirstKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] = v[0] + (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void NonRefIndexerSetterKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        ElementBindingLoggedWrap w = default;
        w.Log = log.AsSpan(t, 1);
        w.S = result.AsSpan(t, 1);
        w[0] = 7 + Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SliceKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v.Slice(0, 1)[0] = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SliceCompoundKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v.Slice(0, 1)[0] += (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalToElementFirstKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        ref int e = ref v[0];
        e = (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void PlainSpanTargetKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[0] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanIndexOnlyKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[(v = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }
#endif
}
