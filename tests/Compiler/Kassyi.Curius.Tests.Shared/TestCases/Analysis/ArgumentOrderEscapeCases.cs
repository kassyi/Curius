// The address of a variable leaves through a library member or a ref struct
// F_: the body of a device function. C_: whether the first argument of Two takes a temporary. A_: whether the target
// of a simple assignment does
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.Curius.Core;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Diagnostics.CodeAnalysis;

namespace ArgumentOrderCases;
public static unsafe partial class Cases
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;
    // ---- types
    [InlineArray(4)]
    public struct B4
    {
        public int E;
    }

    public struct Ix
    {
        public int F;
        public readonly int Length => 1;

        public readonly long this[int i]
        {
            get
            {
                fixed (int* p = &F)
                    return (long)p;
            }
        }
    }

    public struct Pp
    {
        public int F;
        public readonly long Addr
        {
            get
            {
                fixed (int* p = &F)
                    return (long)p;
            }
        }

        public readonly void Deconstruct(out long a, out int b)
        {
            fixed (int* p = &F)
                a = (long)p;
            b = 0;
        }
    }

    public readonly struct Rd
    {
        public readonly int F;
        public void Deconstruct(out long a, out int b)
        {
            fixed (int* p = &F)
                a = (long)p;
            b = 0;
        }
    }

    public struct Ed
    {
        public int F;
    }

    public partial struct Bag
    {
        public long A;
        public int N;
        [GpuDeviceFunction]
        public void Add(in int x)
        {
            fixed (int* p = &x)
                A = (long)p;
            N++;
        }

        public int this[in int i]
        {
            get => 0;
            set
            {
                fixed (int* p = &i)
                    A = (long)p;
            }
        }
    }

    public partial struct Bump
    {
        public int Count;
        public int Length
        {
            get
            {
                Count++;
                return 4;
            }
        }

        public readonly int this[int i] => i;
        [GpuDeviceFunction]
        public int Slice(int a, int b)
        {
            Count += 10;
            return a;
        }

        public int Next
        {
            get
            {
                Count++;
                return 1;
            }
        }
    }

    public interface IBump
    {
        int Hit();
    }

    public struct Bs : IBump
    {
        public int Count;
        public int Hit()
        {
            Count++;
            return 1;
        }
    }

    public ref partial struct Rs
    {
        public ref int R;
        [GpuDeviceFunction]
        public Rs(ref int r)
        {
            R = ref r;
        }
    }

    // ---- callees
    [GpuDeviceFunction]
    static int* LkRos(ref B4 b)
    {
        ReadOnlySpan<int> r = b;
        fixed (int* q = r)
            return q;
    }

    [GpuDeviceFunction]
    static long LkIdx(ref Ix s) => s[^1];
    [GpuDeviceFunction]
    static int* LkFe(ref B4 b)
    {
        foreach (ref readonly int e in b)
        {
            fixed (int* q = &e)
                return q;
        }

        return null;
    }

    [GpuDeviceFunction]
    static long LkPat(ref Pp s)
    {
        if (s is { Addr: var a })
            return a;
        return 0;
    }

    [GpuDeviceFunction]
    static long LkPatD(ref Pp s)
    {
        if (s is (var a, var b))
            return a;
        return 0;
    }

    [GpuDeviceFunction]
    static long LkList(ref Ix s)
    {
        if (s is [var a])
            return a;
        return 0;
    }

    [GpuDeviceFunction]
    static long LkDecRo(ref Rd s)
    {
        var(a, b) = s;
        return a;
    }

    [GpuDeviceFunction]
    static long LkAddr(ref int p)
    {
        fixed (int* q = &p)
            return (long)q;
    }

    [GpuDeviceFunction]
    static void Deconstruct(this in Ed s, out long a, out int b)
    {
        fixed (int* p = &s.F)
            a = (long)p;
        b = 0;
    }

    [GpuDeviceFunction]
    static int T3(((int, int), int) t) => t.Item2;
    [GpuDeviceFunction]
    static int T3b((int, (int, int)) t) => t.Item1;
    [GpuDeviceFunction]
    static void Keep(ref int p, int** slot)
    {
        fixed (int* q = &p)
            *slot = q;
    }

    [GpuDeviceFunction]
    static void MidFp(delegate*<ref int, int**, void> f, ref int p, int** slot)
    {
        f(ref p, slot);
    }

    [GpuDeviceFunction]
    static int HitQ<T>(T v)
        where T : IBump
    {
        return v?.Hit() ?? 0;
    }

    // ---- baselines (expect True)
    [GpuDeviceFunction]
    static int C_Addr(int v)
    {
        int* q = &v;
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddrFn(int v)
    {
        int* q = (int*)LkAddr(ref v);
        return Two(v, *q = 9);
    }

    // ---- the body is visible and the use looks like a read
    [GpuDeviceFunction]
    static int C_EscRos(B4 v)
    {
        int* q = LkRos(ref v);
        return Two(v[0], *q = 9);
    }

    [GpuDeviceFunction]
    static int C_EscFe(B4 v)
    {
        int* q = LkFe(ref v);
        return Two(v[0], *q = 9);
    }

    [GpuDeviceFunction]
    static int C_EscFp(int v)
    {
        int* q = null;
        MidFp(&Keep, ref v, &q);
        return Two(v, *q = 9);
    }

    // ---- a reference that a ref struct keeps
    [GpuDeviceFunction]
    static int C_TopRefStruct(int v)
    {
        Rs s = new Rs(ref v);
        return Two(v, s.R = 9);
    }

    // ---- library
    [GpuDeviceFunction]
    static int C_LibAsPointer(int v)
    {
        int* q = (int*)Unsafe.AsPointer(ref v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_LibAsRef(int v)
    {
        ref int r = ref Unsafe.AsRef(in v);
        return Two(v, r = 9);
    }

    [GpuDeviceFunction]
    static int C_LibCreateSpan(int v)
    {
        Span<int> s = MemoryMarshal.CreateSpan(ref v, 1);
        return Two(v, s[0] = 9);
    }

    [GpuDeviceFunction]
    static int C_LibSpanCtor(int v)
    {
        Span<int> s = new Span<int>(ref v);
        return Two(v, s[0] = 9);
    }

    [GpuDeviceFunction]
    static int C_LibRosCtor(int v)
    {
        ReadOnlySpan<int> s = new ReadOnlySpan<int>(in v);
        return Two(v, Unsafe.AsRef(in s[0]) = 9);
    }

    [GpuDeviceFunction]
    static int C_LibAdd(int v)
    {
        return Two(v, Unsafe.Add(ref v, 0) = 9);
    }

    [GpuDeviceFunction]
    static int C_LibNullable(int? v)
    {
        ref readonly int r = ref Nullable.GetValueRefOrDefaultRef(ref v);
        return Two(v.GetValueOrDefault(), Unsafe.AsRef(in r) = 9);
    }
// ---- direct writes
}
