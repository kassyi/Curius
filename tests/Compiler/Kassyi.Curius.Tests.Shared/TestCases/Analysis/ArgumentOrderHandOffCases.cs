// A reference to a variable leaves through a member that C# calls by itself, or through an instance member of an extension
// block that is called by its class. Most of these bodies do not build as device code yet: only the verdict is tested
// C_: whether the first argument of Two takes a temporary
using System;
using Kassyi.Curius.Core;

namespace ArgumentOrderCases;
public unsafe struct Listed
{
    public int F;
    public readonly int Length => 1;

    public int* this[int i]
    {
        get
        {
            fixed (int* q = &F)
            {
                return q;
            }
        }
    }

    public int* Slice(int start, int length) => this[start];
}

public unsafe struct Sliced
{
    public int F;
    public readonly int Length => 1;
    public readonly int this[int i] => F;

    public int* Slice(int start, int length)
    {
        fixed (int* q = &F)
        {
            return q;
        }
    }
}

public unsafe struct Counted
{
    public int F;
    public int* P;
    public readonly int this[int i] => F;

    public int Length
    {
        get
        {
            fixed (int* q = &F)
            {
                P = q;
            }

            return 1;
        }
    }
}

public ref struct NoItems
{
    public readonly int Current => 0;
    public readonly bool MoveNext() => false;
}

public unsafe struct Enumerated
{
    public int F;
    public int* P;

    public NoItems GetEnumerator()
    {
        fixed (int* q = &F)
        {
            P = q;
        }

        return default;
    }
}

public struct Plain
{
    public int F;
}

public unsafe interface ILeaker
{
    [GpuDeviceFunction]
    int* Leak(ref int v) => null;

    [GpuDeviceFunction]
    static virtual int* LeakStatic(ref int v) => null;
}

public unsafe struct Leaker : ILeaker
{
    public int* Leak(ref int v)
    {
        fixed (int* q = &v)
        {
            return q;
        }
    }

    public static int* LeakStatic(ref int v)
    {
        fixed (int* q = &v)
        {
            return q;
        }
    }
}

public unsafe struct ItemsByRef
{
    public int* P;
    public readonly ref int Current => ref *P;
    public readonly bool MoveNext() => false;
}

public readonly unsafe struct Walked(int f, int** box)
{
    public readonly int F = f;
    public readonly int** Box = box;

    public ItemsByRef GetEnumerator()
    {
        fixed (int* q = &F)
        {
            *Box = q;
        }

        return default;
    }
}

public unsafe partial record struct Recorded(int A)
{
    public int F;
    public long P;

    public int A
    {
        get
        {
            fixed (int* q = &F)
            {
                P = (long)q;
            }

            return 1;
        }
        set => F = value;
    }
}

public static unsafe class CaseExtensions
{
    public static void Deconstruct(this in Plain v, out ReadOnlySpan<int> a, out int b)
    {
        a = new ReadOnlySpan<int>(in v.F);
        b = 1;
    }

    extension(Plain)
    {
        [GpuDeviceFunction]
        public static int Peek(ref int v) => v;
    }

    extension(ref Plain v)
    {
        [GpuDeviceFunction]
        public int* Leak()
        {
            fixed (int* q = &v.F)
            {
                return q;
            }
        }

        public int* Address
        {
            [GpuDeviceFunction]
            get
            {
                fixed (int* q = &v.F)
                {
                    return q;
                }
            }
        }
    }
}

public static unsafe partial class Cases
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;

    [GpuDeviceFunction]
    static int* LeakBy<T>(ref int v, T leaker) where T : ILeaker => leaker.Leak(ref v);

    [GpuDeviceFunction]
    static int* LeakByType<T>(ref int v) where T : ILeaker => T.LeakStatic(ref v);

    [GpuDeviceFunction]
    static void Walk(ref Walked v)
    {
        foreach (ref int e in v)
        {
        }
    }

    [GpuDeviceFunction]
    static int C_ListPatternSlice(int x)
    {
        Listed v = default;
        if (v is [.. var q])
        {
            return Two(v.F, *q = 9);
        }

        return x;
    }

    [GpuDeviceFunction]
    static int C_ListPatternSliceAlone(int x)
    {
        Sliced v = default;
        if (v is [.. var q])
        {
            return Two(v.F, *q = 9);
        }

        return x;
    }

    [GpuDeviceFunction]
    static int C_ListPatternIndexer(int x)
    {
        Listed v = default;
        if (v is [var q])
        {
            return Two(v.F, *q = 9);
        }

        return x;
    }

    [GpuDeviceFunction]
    static int C_ListPatternLength(int x)
    {
        Counted v = default;
        if (v is [77])
        {
            return 0;
        }

        return Two(v.F, *v.P = 9);
    }

    [GpuDeviceFunction]
    static int C_ExtensionDeconstruct(int x)
    {
        Plain v = default;
        var (r, _) = v;
        return Two(r[0], v.F = 9);
    }

    [GpuDeviceFunction]
    static int C_ExtensionDeconstructPattern(int x)
    {
        Plain v = default;
        if (v is (var r, 1))
        {
            return Two(r[0], v.F = 9);
        }

        return x;
    }

    [GpuDeviceFunction]
    static int C_Spread(int x)
    {
        Enumerated v = default;
        Span<int> s = [.. v];
        int* q = v.P;
        return Two(*q, v.F = 9);
    }

    [GpuDeviceFunction]
    static int C_DefaultInterfaceMember(int x)
    {
        int v = x;
        int* q = LeakBy<Leaker>(ref v, default);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_StaticInterfaceMember(int x)
    {
        int v = x;
        int* q = LeakByType<Leaker>(ref v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_ForEachOverStruct(int x)
    {
        int* q = null;
        Walked v = new Walked(x, &q);
        Walk(ref v);
        return Two(v.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_RecordDeconstruct(int x)
    {
        Recorded v = default;
        v.Deconstruct(out int a);
        return Two(v.F, *(int*)v.P = 9);
    }

    [GpuDeviceFunction]
    static int C_InstanceMemberByClass(int x)
    {
        Plain v = default;
        int* q = CaseExtensions.Leak(ref v);
        return Two(v.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_InstanceGetterByClass(int x)
    {
        Plain v = default;
        int* q = CaseExtensions.get_Address(ref v);
        return Two(v.F, *q = 9);
    }

    // Peek only reads its argument, so no pointer refers to v
    [GpuDeviceFunction]
    static int C_StaticMemberByClass(int x, int* a)
    {
        int v = x;
        int w = CaseExtensions.Peek(ref v);
        return Two(v, *a = w);
    }

    // The macro parameter is the variable until it is bound to other memory
    [GpuDeviceFunction]
    static int C_MacroParameterRebound(int x, int* a)
    {
        int v = x;
        int r = 0;
        Gpu.ForUnroll(ref v, 0, 1, (ref int p, int i) =>
        {
            p = ref *a;
            r = Two(p, *a = 9);
        });
        return r;
    }
}
