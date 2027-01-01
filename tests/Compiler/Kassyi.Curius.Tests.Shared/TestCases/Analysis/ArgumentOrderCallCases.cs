// Calls that no call syntax shows, in a body and in an argument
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
    [GpuDeviceFunction]
    static int Two(Sv a, int b) => a.F * 1000 + b;
    [GpuDeviceFunction]
    static int Two(B4 a, int b) => a[0] * 1000 + b;
    [GpuDeviceFunction]
    static int TIn(in int a) => a;
    [GpuDeviceFunction]
    static int SetR(ref int a)
    {
        a = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int SetO(out int a)
    {
        a = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int RdIn(in int a) => a;
    // ---- types
    public partial struct Sv
    {
        public int F;
        public int G;
        public fixed int B[4];
        [GpuDeviceFunction]
        public int Bump()
        {
            F = 9;
            return 1;
        }

        [GpuDeviceFunction]
        public int Get() => F;
        public int Next
        {
            get
            {
                F++;
                return F;
            }
        }

        public int Prop
        {
            get
            {
                return F;
            }

            set
            {
                F = value;
            }
        }

        [GpuDeviceFunction]
        public long Addr1()
        {
            fixed (int* q = &F)
            {
                return (long)q;
            }
        }

        [GpuDeviceFunction]
        public int C_NThis() => Two(this, F = 9);
        [GpuDeviceFunction]
        public int C_NThisCall() => Two(Get(), F = 9);
        [GpuDeviceFunction]
        public int C_NThisFld() => Two(F, Bump());
    }

    [InlineArray(4)]
    public struct B4
    {
        public int E;
    }

    public struct Pt
    {
        public int F;
        public int G;
    }

    [GpuDeviceFunction]
    static int TakeP(Pt q) => q.F;
    public struct Wv
    {
        public int* P;
        public ref int Value => ref *P;
    }

    public struct Tb
    {
        public int* P;
        public static bool operator true (Tb a)
        {
            *a.P = 99;
            return true;
        }

        public static bool operator false (Tb a)
        {
            *a.P = 99;
            return false;
        }
    }

    public struct Pw
    {
        public int* P;
        public int F;
    }

    [GpuDeviceFunction]
    static ref int GetPinnableReference(this ref Pw s)
    {
        *s.P = 99;
        return ref s.F;
    }

    public struct Dw : IDisposable
    {
        public int* P;
        public void Dispose()
        {
            *P = 99;
        }
    }

    public struct Sx
    {
        public int* P;
        public int F;
        public int V
        {
            get
            {
                return F;
            }

            set
            {
                P[6] = 3;
                F = value;
            }
        }
    }

    public struct Cv
    {
        public int* P;
        public static implicit operator int (Cv c)
        {
            *c.P = 99;
            return 1;
        }
    }

    public struct Sh
    {
        public int* P;
        public int G
        {
            get
            {
                *P = 99;
                return 1;
            }
        }
    }

    public struct Tm
    {
        public int V;
        public int* P;
        [GpuOperatorMacro(typeof(Cases), nameof(AndTm))]
        public static Tm operator &(Tm a, Tm b)
        {
            Tm r = default;
            r.V = a.V + b.V;
            return r;
        }

        [GpuOperatorMacro(typeof(Cases), nameof(OrTm))]
        public static Tm operator |(Tm a, Tm b)
        {
            Tm r = default;
            r.V = a.V + b.V;
            return r;
        }

        public static bool operator true (Tm a)
        {
            a.P[6] = 3;
            return a.V == 0;
        }

        public static bool operator false (Tm a)
        {
            a.P[6] = 3;
            return a.V == 0;
        }
    }

    [GpuDeviceFunction]
    public static void AndTm(ref Tm r, in Tm a, in Tm b)
    {
        r.V = a.V + b.V;
    }

    [GpuDeviceFunction]
    public static void OrTm(ref Tm r, in Tm a, in Tm b)
    {
        r.V = a.V + b.V;
    }

    public struct Su
    {
        public int F;
        [UnscopedRef]
        public ref int R => ref F;
    }

    public struct Hp
    {
        public int* Q;
        public long L;
    }

    public struct Mail
    {
        public volatile int Ready;
        public int Data;
    }

    public struct P2
    {
        public int* P;
        public int F;
    }

    public ref struct Rq : IDisposable
    {
        public int* P;
        public void Dispose()
        {
            *P = 99;
        }

        void IDisposable.Dispose()
        {
        }
    }

    public interface IDef
    {
        void M(ref int d);
    }

    public struct Def : IDef
    {
        public int* P;
        public void M(ref int d)
        {
            *P = 99;
        }
    }

    public struct Sc
    {
        public static int V;
        static Sc()
        {
            V = 99;
        }

        public static int Q;
    }

    // ---- a write through a member that returns a reference, in a function
    [GpuDeviceFunction]
    static int F_RefMemberAsg(Wv w)
    {
        w.Value = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_RefMemberCmp(Wv w)
    {
        w.Value += 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_RefMemberInc(Wv w)
    {
        w.Value++;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_RefMemberRef(Wv w)
    {
        return SetR(ref w.Value);
    }

    [GpuDeviceFunction]
    static int F_RefMemberPar(Wv w)
    {
        (w.Value) = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_RefMemberTup(Wv w)
    {
        int a;
        (w.Value, a) = (9, 1);
        return a;
    }

    [GpuDeviceFunction]
    static int C_RefMemberAsg(int* p, Wv w) => Two(p[0], F_RefMemberAsg(w));
    [GpuDeviceFunction]
    static int C_RefMemberCmp(int* p, Wv w) => Two(p[0], F_RefMemberCmp(w));
    [GpuDeviceFunction]
    static int C_RefMemberInc(int* p, Wv w) => Two(p[0], F_RefMemberInc(w));
    [GpuDeviceFunction]
    static int C_RefMemberRef(int* p, Wv w) => Two(p[0], F_RefMemberRef(w));
    [GpuDeviceFunction]
    static int C_RefMemberPar(int* p, Wv w) => Two(p[0], F_RefMemberPar(w));
    [GpuDeviceFunction]
    static int C_RefMemberTup(int* p, Wv w) => Two(p[0], F_RefMemberTup(w));
    // ---- in a function: operator true, an extension GetPinnableReference, Dispose of a type parameter, a setter
    [GpuDeviceFunction]
    static int F_ImplicitTrue(Tb f)
    {
        if (f)
        {
            return 1;
        }

        return 2;
    }

    [GpuDeviceFunction]
    static int F_ImplicitPin(Pw w)
    {
        fixed (int* q = w)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_ImplicitDisp<T>(T d)
        where T : struct, IDisposable
    {
        using (d)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_ImplicitSet(Sx s)
    {
        s.V = 1;
        return 1;
    }

    [GpuDeviceFunction]
    static int C_ImplicitTrue(int* p, Tb f) => Two(p[0], F_ImplicitTrue(f));
    [GpuDeviceFunction]
    static int C_ImplicitPin(int* p, Pw w) => Two(p[0], F_ImplicitPin(w));
    [GpuDeviceFunction]
    static int C_ImplicitDisp(int* p, Dw d) => Two(p[0], F_ImplicitDisp(d));
    [GpuDeviceFunction]
    static int C_ImplicitSet(int* p, Sx s) => Two(p[0], F_ImplicitSet(s));
    // ---- the same in the argument itself
    [GpuDeviceFunction]
    static int C_DirectCond(int* p, Tb f) => Two(p[0], f ? 1 : 2);
    [GpuDeviceFunction]
    static int C_DirectIn(int* p, Cv c) => Two(p[0], TIn(c));
    [GpuDeviceFunction]
    static int C_DirectArrow(int* p, Sh* q) => Two(p[0], q->G);
    // ---- a tuple conversion of a deconstruction, operator macros
    [GpuDeviceFunction]
    static int F_OperatorTup((Cv, int) v)
    {
        int u;
        int b;
        (u, b) = v;
        return u;
    }

    [GpuDeviceFunction]
    static int C_OperatorTup(int* p, (Cv, int) v) => Two(p[0], F_OperatorTup(v));
    [GpuDeviceFunction]
    static int F_OperatorMacro(Tm a, Tm b)
    {
        Tm c = a && b;
        return c.V;
    }

    [GpuDeviceFunction]
    static int C_OperatorMacro(int* p, Tm a, Tm b) => Two(p[6], F_OperatorMacro(a, b));
    // ---- a tuple cast
    [GpuDeviceFunction]
    static void A_TupleCastIndex(int* p, (Cv, int) t)
    {
        p[(((int, int))t).Item2] = p[0];
    }

    [GpuDeviceFunction]
    static int C_TupleCastIn(int* p, (Cv, int) t) => Two(p[0], TIn((((int, int))t).Item2));
    // ---- an element as the target: a user-defined &&, a chained assignment, a read after a wait for another thread
    [GpuDeviceFunction]
    static void A_OperatorAndToElement(int* p, Tm* w, Tm a, Tm b)
    {
        w[p[6]] = a && b;
    }

    [GpuDeviceFunction]
    static void A_ChainedToElement(int[] o, Su s)
    {
        o[s.F] = s.R = 1;
    }

    [GpuDeviceFunction]
    static int Wait(Mail* m)
    {
        for (int n = 0; n < 5000000; n++)
        {
            if (m->Ready != 0)
            {
                return 1;
            }
        }

        return 2;
    }

    [GpuDeviceFunction]
    static int F_WaitLoop(Mail* m)
    {
        for (int n = 0; n < 5000000; n++)
        {
            if (m->Ready != 0)
            {
                return 1;
            }
        }

        return 2;
    }

    [GpuDeviceFunction]
    static int C_WaitThenRead(Mail* m) => Two(Wait(m), m->Data);
    [GpuDeviceFunction]
    static void A_WaitInIndex(int[] o, Mail* m)
    {
        o[Wait(m)] = m->Data;
    }

    // ---- the address of v leaves a function
    [GpuDeviceFunction]
    static int* AddrP(ref int a)
    {
        fixed (int* q = &a)
        {
            return q;
        }
    }

    [GpuDeviceFunction]
    static Hp AddrS(ref int a)
    {
        Hp h = default;
        fixed (int* q = &a)
        {
            h.Q = q;
        }

        return h;
    }

    [GpuDeviceFunction]
    static long AddrL(ref int a)
    {
        fixed (int* q = &a)
        {
            return (long)q;
        }
    }

    [GpuDeviceFunction]
    static void AddrF(ref int a, ref Hp h)
    {
        fixed (int* q = &a)
        {
            h.Q = q;
        }
    }

    [GpuDeviceFunction]
    static void AddrD(ref int a, int** d)
    {
        fixed (int* q = &a)
        {
            *d = q;
        }
    }

    [GpuDeviceFunction]
    static long AddrRec(ref int a, int n)
    {
        if (n > 0)
        {
            return AddrRec(ref a, n - 1);
        }

        fixed (int* q = &a)
        {
            return (long)q;
        }
    }

    [GpuDeviceFunction]
    static long AddrMa(ref int a, int n)
    {
        if (n > 0)
        {
            return AddrMb(ref a, n - 1);
        }

        return 0;
    }

    [GpuDeviceFunction]
    static long AddrMb(ref int a, int n)
    {
        if (n > 0)
        {
            return AddrMa(ref a, n - 1);
        }

        fixed (int* q = &a)
        {
            return (long)q;
        }
    }

    [GpuDeviceFunction]
    static int C_AddressRet(int v)
    {
        int* q = AddrP(ref v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddressStr(int v)
    {
        int* q = AddrS(ref v).Q;
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddressLong(int v)
    {
        int* q = (int*)AddrL(ref v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddressFld(int v)
    {
        Hp h = default;
        AddrF(ref v, ref h);
        return Two(v, *h.Q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddressPtr(int v)
    {
        int* q = null;
        AddrD(ref v, &q);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddressUnroll(int v)
    {
        int* q = null;
        Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
        {
            fixed (int* t = &c)
            {
                q = t;
            }
        });
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddressRec(int v)
    {
        int* q = (int*)AddrRec(ref v, 2);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_AddressMut(int v)
    {
        int* q = (int*)AddrMa(ref v, 2);
        return Two(v, *q = 9);
    }

    // ---- a write to an element of an inline array inside a struct
    [GpuDeviceFunction]
    static int C_InlineArrayElement(Sv s) => Two(s, s.B[0] = 9);
    // ---- two GetPinnableReference; a ref struct with both Dispose
    [GpuDeviceFunction]
    static ref int GetPinnableReference(this ref P2 s)
    {
        *s.P = 99;
        return ref s.F;
    }

    [GpuDeviceFunction]
    static int F_ChosenPin(P2 w)
    {
        fixed (int* q = w)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int C_ChosenPin(int* p, P2 w) => Two(p[0], F_ChosenPin(w));
    [GpuDeviceFunction]
    static int F_ChosenUse(int* p)
    {
        Rq d = default;
        d.P = p;
        using (d)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int C_ChosenUse(int* p) => Two(p[0], F_ChosenUse(p));
    // ---- kinds of operation that the walk does not list
    [GpuDeviceFunction]
    static int F_KindLock(object o)
    {
        lock (o)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_KindFnPtr(delegate*<int, int> f) => f(1);
    [GpuDeviceFunction]
    static int F_KindAnon(int x)
    {
        var a = new
        {
            X = x
        };
        return a.X;
    }

    [GpuDeviceFunction]
    static int F_KindListPat(int[] a) => a is [1, ..] ? 1 : 0;
    [GpuDeviceFunction]
    static int F_KindNewT<T>()
        where T : new()
    {
        T t = new T();
        return 1;
    }

    [GpuDeviceFunction]
    static int F_KindDyn(dynamic d)
    {
        return d.X;
    }

    // ---- a member behind an interface constraint, and library members
    [GpuDeviceFunction]
    static int F_LibraryIface<T>(T s, int x)
        where T : struct, IDef
    {
        s.M(ref x);
        return x;
    }

    [GpuDeviceFunction]
    static int F_LibraryVecCopy(System.Numerics.Vector3 v, Span<float> s)
    {
        v.CopyTo(s);
        return 1;
    }

    [GpuDeviceFunction]
    static int F_LibraryTryFormat(Span<char> s) => 7.TryFormat(s, out int w) ? 1 : 2;
    [GpuDeviceFunction]
    static int F_LibraryStaticCtor() => Sc.Q;
    [GpuDeviceFunction]
    static int F_LibraryAsRef(Func<int> f)
    {
        ref Func<int> r = ref Unsafe.AsRef(in f);
        return r();
    }

    // ---- a user-defined conversion, condition, arrow or tuple cast in a body
    [GpuDeviceFunction]
    static int F_BodyCond(Tb f) => f ? 1 : 2;
    [GpuDeviceFunction]
    static int F_BodyIn(Cv c) => TIn(c);
    [GpuDeviceFunction]
    static int F_BodyArrow(Sh* q) => q->G;
    [GpuDeviceFunction]
    static int F_BodyCast((Cv, int) t) => (((int, int))t).Item2;
    public static class Q5
    {
        public struct Ci
        {
            public int V;
            public static int* SP;
            public static implicit operator Ci(int a)
            {
                *SP = 99;
                return default;
            }
        }

        [GpuDeviceFunction]
        static int Two(int a, Ci b) => a * 1000 + b.V;
        [GpuDeviceFunction]
        static int C_ConvertConst(int* p) => Two(p[0], 1);
        [GpuDeviceFunction]
        static int F_ConvertConst()
        {
            Ci c = 1;
            return c.V;
        }
    }
}
