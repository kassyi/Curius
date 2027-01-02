// A function takes a reference that nobody can write through, and gives it back or keeps it. Most of these bodies do not
// build as device code yet: only the verdict is tested
// C_: whether the first argument of Two takes a temporary
using System;
using Kassyi.Curius.Core;
using System.Runtime.CompilerServices;
using System.Diagnostics.CodeAnalysis;

namespace ArgumentOrderCases;
public static unsafe partial class Cases
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;

    [InlineArray(4)]
    public struct B4
    {
        public int E;
    }

    public ref struct Keeper
    {
        public ref readonly int F;
    }

    public ref struct Holder(ref B4 b)
    {
        public ReadOnlySpan<int> S = b;
    }

    public ref struct FieldKeeper(ref int a)
    {
        public ref readonly int F = ref a;
    }

    public readonly struct Split
    {
        public readonly int F;
        public readonly int G;

        [UnscopedRef]
        public void Deconstruct(out Keeper a, out int b)
        {
            a = default;
            a.F = ref F;
            b = 0;
        }

        public void Deconstruct(out int a, out int b, out int c)
        {
            a = F;
            b = G;
            c = 0;
        }
    }

    public struct Ops
    {
        public int F;

        public static ReadOnlySpan<int> operator +(in Ops a, int b) => new(in a.F);

        public static implicit operator ReadOnlySpan<int>(in Ops a) => new(in a.F);
    }

    public struct Indexed
    {
        public int F;
        public readonly int Length => 1;

        [UnscopedRef]
        public readonly ref readonly int this[int i] => ref F;
    }

    public struct Ranged
    {
        public int F;
        public readonly int Length => 1;

        public readonly Keeper this[int i]
        {
            [UnscopedRef]
            get
            {
                Keeper k = default;
                k.F = ref F;
                return k;
            }
        }

        [UnscopedRef]
        public readonly ReadOnlySpan<int> Slice(int start, int length) => new(in F);
    }

    [GpuDeviceFunction]
    static ReadOnlySpan<int> G_SpanOfInlineArray(ref B4 b) => b;

    [GpuDeviceFunction]
    static int C_SpanOfInlineArray(int x)
    {
        B4 b = default;
        var r = G_SpanOfInlineArray(ref b);
        return Two(r[0], (b = default)[1]);
    }

    [GpuDeviceFunction]
    static ref readonly int G_SpanInLocal(ref B4 b)
    {
        ReadOnlySpan<int> s = b;
        return ref s[0];
    }

    [GpuDeviceFunction]
    static int C_SpanInLocal(int x)
    {
        B4 b = default;
        ref readonly int r = ref G_SpanInLocal(ref b);
        return Two(r, (b = default)[1]);
    }

    [GpuDeviceFunction]
    static ReadOnlySpan<int> G_SpanOfWritableSpan(ref B4 b) => (Span<int>)b;

    [GpuDeviceFunction]
    static int C_SpanOfWritableSpan(int x)
    {
        B4 b = default;
        var r = G_SpanOfWritableSpan(ref b);
        return Two(r[0], (b = default)[1]);
    }

    [GpuDeviceFunction]
    static ReadOnlySpan<int> G_SliceOfIn(in B4 b) => b[1..];

    [GpuDeviceFunction]
    static int C_SliceOfIn(int x)
    {
        B4 b = default;
        var r = G_SliceOfIn(in b);
        return Two(r[0], (b = default)[1]);
    }

    [GpuDeviceFunction]
    static ref readonly int G_SpanInField(ref B4 b)
    {
        var h = new Holder(ref b);
        return ref h.S[0];
    }

    [GpuDeviceFunction]
    static int C_SpanInField(int x)
    {
        B4 b = default;
        ref readonly int r = ref G_SpanInField(ref b);
        return Two(r, (b = default)[1]);
    }

    [GpuDeviceFunction]
    static FieldKeeper G_RefFieldInitializer(ref int v) => new(ref v);

    [GpuDeviceFunction]
    static int C_RefFieldInitializer(int x)
    {
        int v = x;
        var r = G_RefFieldInitializer(ref v);
        return Two(r.F, v = 9);
    }

    [GpuDeviceFunction]
    static Keeper G_RefFieldRebound(ref int v)
    {
        Keeper k = default;
        k.F = ref v;
        return k;
    }

    [GpuDeviceFunction]
    static int C_RefFieldRebound(int x)
    {
        int v = x;
        var r = G_RefFieldRebound(ref v);
        return Two(r.F, v = 9);
    }

    [GpuDeviceFunction]
    static ref readonly int G_ForEach(ref B4 b)
    {
        foreach (ref readonly int e in b)
        {
            return ref e;
        }

        return ref b[0];
    }

    [GpuDeviceFunction]
    static int C_ForEach(int x)
    {
        B4 b = default;
        ref readonly int r = ref G_ForEach(ref b);
        return Two(r, (b = default)[1]);
    }

    [GpuDeviceFunction]
    static Keeper G_ForEachIntoField(ref B4 b)
    {
        Keeper k = default;
        foreach (ref readonly int e in b)
        {
            k.F = ref e;
        }

        return k;
    }

    [GpuDeviceFunction]
    static int C_ForEachIntoField(int x)
    {
        B4 b = default;
        var r = G_ForEachIntoField(ref b);
        return Two(r.F, (b = default)[1]);
    }

    [GpuDeviceFunction]
    static ReadOnlySpan<int> G_OperatorByIn(ref Ops v) => v + 1;

    [GpuDeviceFunction]
    static int C_OperatorByIn(int x)
    {
        Ops v = default;
        var r = G_OperatorByIn(ref v);
        return Two(r[0], (v = default).F);
    }

    [GpuDeviceFunction]
    static ReadOnlySpan<int> G_ConversionByIn(ref Ops v) => v;

    [GpuDeviceFunction]
    static int C_ConversionByIn(int x)
    {
        Ops v = default;
        var r = G_ConversionByIn(ref v);
        return Two(r[0], (v = default).F);
    }

    [GpuDeviceFunction]
    static ref readonly int G_IndexFromEnd(ref Indexed v) => ref v[^1];

    [GpuDeviceFunction]
    static int C_IndexFromEnd(int x)
    {
        Indexed v = default;
        ref readonly int r = ref G_IndexFromEnd(ref v);
        return Two(r, (v = default).F);
    }

    [GpuDeviceFunction]
    static Keeper G_KeeperFromEnd(ref Ranged v) => v[^1];

    [GpuDeviceFunction]
    static int C_KeeperFromEnd(int x)
    {
        Ranged v = default;
        var r = G_KeeperFromEnd(ref v);
        return Two(r.F, (v = default).F);
    }

    [GpuDeviceFunction]
    static ReadOnlySpan<int> G_RangeBySlice(ref Ranged v) => v[0..];

    [GpuDeviceFunction]
    static int C_RangeBySlice(int x)
    {
        Ranged v = default;
        var r = G_RangeBySlice(ref v);
        return Two(r[0], (v = default).F);
    }

    [GpuDeviceFunction]
    static Keeper G_Deconstruct(ref Split v)
    {
        var (a, _) = v;
        return a;
    }

    [GpuDeviceFunction]
    static int C_Deconstruct(int x)
    {
        Split v = default;
        var r = G_Deconstruct(ref v);
        return Two(r.F, (v = default).F);
    }

    [GpuDeviceFunction]
    static int G_NDeconstruct(ref Split v)
    {
        var (a, _, _) = v;
        return a;
    }

    [GpuDeviceFunction]
    static int C_NDeconstruct(int x)
    {
        Split v = default;
        int w = x;
        int t = G_NDeconstruct(ref v);
        return Two(w, (v = default).F + t);
    }

    [GpuDeviceFunction]
    static int G_NForEach(ref B4 b)
    {
        int s = 0;
        foreach (ref readonly int e in b)
        {
            s += e;
        }

        return s;
    }

    [GpuDeviceFunction]
    static int C_NForEach(int x)
    {
        B4 b = default;
        int t = G_NForEach(ref b);
        return Two(t, (b = default)[1]);
    }

    // The loop variable is another name in the caller itself
    [GpuDeviceFunction]
    static int C_ScopedForEach(int x)
    {
        B4 b = default;
        foreach (scoped ref int e in b)
        {
            return Two(e, (b = default)[1]);
        }

        return 0;
    }
}
