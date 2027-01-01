// Reads and writes of a named variable, its second names, and the bodies that write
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
    static int Two(Pt a, int b) => a.F * 1000 + b;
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
    [GpuDeviceFunction]
    static int Id(int a) => a;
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

        public int this[int i]
        {
            get
            {
                return F + i;
            }

            set
            {
                F = value;
            }
        }

        public int Auto { get; set; }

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
        [GpuDeviceFunction]
        public int C_NThisProp() => Two(Prop, F = 9);
        [GpuDeviceFunction]
        public int C_NThisNext() => Two(F, Next);
        public int Q
        {
            get
            {
                return Two(field, field = 9);
            }

            set
            {
                field = value;
            }
        }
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
        public int S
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
    }

    [GpuDeviceFunction]
    static int TakeP(Pt q) => q.F;
    public struct Cw
    {
        public int F;
        public Cw(int* p)
        {
            *p = 99;
            F = 1;
        }
    }

    public struct Cr
    {
        public int F;
        public Cr(ref int a)
        {
            a = 9;
            F = 1;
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

    public struct Cq
    {
        public int* P;
        public static implicit operator int (Cq c)
        {
            return *c.P;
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

        public int R
        {
            get
            {
                return *P;
            }
        }
    }

    public struct Op
    {
        public int V;
        public static Op operator +(Op a, Op b)
        {
            return a;
        }

        public static Op operator -(Op a)
        {
            return a;
        }

        public static Op operator ++(Op a)
        {
            return a;
        }
    }

    public struct Ow
    {
        public int* P;
        public static Ow operator +(Ow a, Ow b)
        {
            *a.P = 99;
            return a;
        }

        public static Ow operator -(Ow a)
        {
            *a.P = 99;
            return a;
        }

        public static Ow operator ++(Ow a)
        {
            *a.P = 99;
            return a;
        }
    }

    public delegate long Fa(ref int a);
    public delegate int Fd();
    [GpuDeviceFunction]
    static long AddrX(this ref int a)
    {
        fixed (int* q = &a)
        {
            return (long)q;
        }
    }

    [GpuDeviceFunction]
    static long ViaRecv(ref Sv s) => s.Addr1();
    [GpuDeviceFunction]
    static long AddrRl(ref int a)
    {
        ref int r = ref a;
        fixed (int* q = &r)
        {
            return (long)q;
        }
    }

    [GpuDeviceFunction]
    static ref int GetPinnableReference(this ref Sv s) => ref s.F;
    [GpuDeviceFunction]
    static int BumpP(Sv* q)
    {
        return q->Bump();
    }

    [GpuDeviceFunction]
    static int BumpR(ref Sv s)
    {
        return s.Bump();
    }

    // ---- two arguments that write or read one variable, and an index that is written
    [GpuDeviceFunction]
    static int C_NArgWr(int v) => Two(v = 9, v);
    [GpuDeviceFunction]
    static int C_NArgWw(int v) => Two(v = 1, v = 2);
    [GpuDeviceFunction]
    static int C_NArgRw(int v) => Two(v, v = 9);
    [GpuDeviceFunction]
    static void A_NAsgIdx(int* p, int i)
    {
        p[i] = i = 2;
    }

    [GpuDeviceFunction]
    static void A_NAsgIdxW(int* p, int i)
    {
        p[i = 1] = i;
    }

    // ---- operators
    [GpuDeviceFunction]
    static int C_NIncPost(int v) => Two(v, v++);
    [GpuDeviceFunction]
    static int C_NIncPre(int v) => Two(v, ++v);
    [GpuDeviceFunction]
    static int C_NDecPost(int v) => Two(v--, v);
    [GpuDeviceFunction]
    static int C_NParen(int v) => Two(v, (v) = 9);
    [GpuDeviceFunction]
    static int C_NParenR(int v) => Two((v), v = 9);
    [GpuDeviceFunction]
    static int C_NCastR(long v) => Two((int)v, (int)(v = 9));
    [GpuDeviceFunction]
    static int C_NCheckedR(int v) => Two(checked(v + 1), v = 9);
    [GpuDeviceFunction]
    static int C_NNest(int v, int w) => Two(v, w = (v = 9));
    [GpuDeviceFunction]
    static int C_NCmp(int v) => Two(v, v += 9);
    [GpuDeviceFunction]
    static int C_NCmpR(int v, int w) => Two(v = 9, w += v);
    [GpuDeviceFunction]
    static int C_NBin(int v) => Two(v, 1 + (v = 9));
    [GpuDeviceFunction]
    static int C_NBinR(int v) => Two(1 + v, v = 9);
    [GpuDeviceFunction]
    static int C_NCondW(int v, bool c) => Two(v, c ? (v = 9) : 0);
    [GpuDeviceFunction]
    static int C_NCondR(int v, bool c) => Two(c ? v : 0, v = 9);
    [GpuDeviceFunction]
    static int C_NCondC(int v) => Two(v = 0, v > 0 ? 1 : 2);
    [GpuDeviceFunction]
    static int C_NNeg(int v) => Two(-v, v = 9);
    [GpuDeviceFunction]
    static int C_NDeref(int* p, int* q) => Two(*p, *q = 9);
    [GpuDeviceFunction]
    static int C_NDerefAl(int v)
    {
        int* q = &v;
        return Two(*q, v = 9);
    }

    [GpuDeviceFunction]
    static int C_NAddrOf(int v)
    {
        int* q = null;
        return Two(Id((int)(long)(q = &v)), 1);
    }

    [GpuDeviceFunction]
    static int C_NElem(int* p, int* q) => Two(p[0], q[0] = 9);
    [GpuDeviceFunction]
    static int C_NElemIdx(int* p, int i) => Two(p[i], i = 2);
    [GpuDeviceFunction]
    static int C_NElemIdxW(int* p, int i) => Two(i, p[i = 2]);
    [GpuDeviceFunction]
    static int C_NFld(Sv s) => Two(s.F, s.F = 9);
    [GpuDeviceFunction]
    static int C_NFldG(Sv s) => Two(s.G, s.F = 9);
    [GpuDeviceFunction]
    static int C_NFldWhole(Sv s, Sv t) => Two(s.F, (s = t).F);
    [GpuDeviceFunction]
    static int C_NArrow(Sv* p, Sv* q) => Two(p->F, q->F = 9);
    [GpuDeviceFunction]
    static int C_NArrowAl(Sv s)
    {
        Sv* q = &s;
        return Two(q->F, s.F = 9);
    }

    [GpuDeviceFunction]
    static int C_NRebind(int a0, int a1)
    {
        ref int r = ref a0;
        return Two(r, (r = ref a1));
    }

    [GpuDeviceFunction]
    static int C_NRebindW(int a0, int a1)
    {
        ref int r = ref a0;
        return Two((r = ref a1), r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRebindArg(int a0, int a1)
    {
        ref int r = ref a0;
        return Two(SetR(ref r), (r = ref a1));
    }

    [GpuDeviceFunction]
    static int C_NRefLocal(int a0)
    {
        ref int r = ref a0;
        return Two(r, r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRefParam(ref int r) => Two(r, r = 9);
    [GpuDeviceFunction]
    static int C_NOutVarPat(int v, object o) => Two(o is int y ? y : 0, v);
    [GpuDeviceFunction]
    static int C_NPatW(int v) => Two(v, Id(v)is var y ? (v = y + 1) : 0);
    [GpuDeviceFunction]
    static int C_NTupR(int v) => Two((v, 1).Item1, v = 9);
    [GpuDeviceFunction]
    static int C_NUserOp(Op a, int v) => Two((a + a).V, v = 9);
    [GpuDeviceFunction]
    static int C_NUserOpW(int* p, Ow a) => Two(p[0], (a + a).P == null ? 1 : 2);
    [GpuDeviceFunction]
    static int C_NUserNegW(int* p, Ow a) => Two(p[0], (-a).P == null ? 1 : 2);
    [GpuDeviceFunction]
    static int C_NUserIncW(int* p, Ow a) => Two(p[0], (a++).P == null ? 1 : 2);
    [GpuDeviceFunction]
    static int C_NConvRd(int* p, Cq c) => Two(c, *p = 9);
    [GpuDeviceFunction]
    static int C_NConvRdCast(int* p, Cq c) => Two((int)c, *p = 9);
    [GpuDeviceFunction]
    static int C_NConvWrCast(int* p, Cv c) => Two(p[0], (int)c);
    // ---- places: conditional references, static fields, buffers, inline arrays, out declarations
    [GpuDeviceFunction]
    static int C_NCondRefC(int a, int b, int c) => Two(c = 0, (c > 0 ? ref a : ref b) = 9);
    [GpuDeviceFunction]
    static int C_NCondRefT(int a, int b, int c) => Two(a, (c > 0 ? ref a : ref b) = 9);
    [GpuDeviceFunction]
    static int C_NCondRefF(int a, int b, int c) => Two(b, (c > 0 ? ref a : ref b) = 9);
    [GpuDeviceFunction]
    static int C_NStatic(int v) => Two(Sc.Q, Sc.Q = 9);
    [GpuDeviceFunction]
    static int C_NBufEl(Sv s) => Two(s.B[0], s.B[1] = 9);
    [GpuDeviceFunction]
    static int C_NBufIdx(Sv s, int i) => Two(i, s.B[i = 1] = 9);
    [GpuDeviceFunction]
    static int C_NInlIdx(B4 b, int i) => Two(i, b[i = 1] = 9);
    [GpuDeviceFunction]
    static int C_NInlEl(B4 b) => Two(b, b[0] = 9);
    [GpuDeviceFunction]
    static int C_NInlRd(B4 b) => Two(b[0], b[1] = 9);
    [GpuDeviceFunction]
    static int C_NDeclOut(int v) => Two(SetO(out int y), y);
    [GpuDeviceFunction]
    static int C_NDeclOutW(int v) => Two(v, SetO(out v));
    // ---- members: getters, setters, indexers
    [GpuDeviceFunction]
    static int C_NGetMut(Sv s) => Two(s.F, s.Next);
    [GpuDeviceFunction]
    static int C_NGetMutR(Sv s) => Two(s.Next, s.F);
    [GpuDeviceFunction]
    static int C_NGetRecv(Sv s) => Two(s.Prop, s.F = 9);
    [GpuDeviceFunction]
    static int C_NAutoRecv(Sv s) => Two(s.Auto, s.F = 9);
    [GpuDeviceFunction]
    static int C_NIdxRecv(Sv s) => Two(s[1], s.F = 9);
    [GpuDeviceFunction]
    static int C_NIdxArg(Sv s, int i) => Two(i, s[i = 1]);
    [GpuDeviceFunction]
    static int C_NSetW(Sv s) => Two(s.F, s.Prop = 9);
    [GpuDeviceFunction]
    static int C_NSetCmp(Sv s) => Two(s.F, s.Prop += 9);
    [GpuDeviceFunction]
    static int C_NArrowGet(Sh* h, int* p) => Two(h->R, *p = 9);
    [GpuDeviceFunction]
    static int C_NArrowMut(Sv* q, int* p) => Two(p[0], q->Next);
    [GpuDeviceFunction]
    static int C_NIntr(int v) => Two(ThreadIndex.X, v = 9);
    // ---- receivers and arguments of a call
    [GpuDeviceFunction]
    static int C_NRecv(Sv s) => Two(s.Get(), s.F = 9);
    [GpuDeviceFunction]
    static int C_NRecvW(Sv s) => Two(s.F, s.Bump());
    [GpuDeviceFunction]
    static int C_NRecvPtr(Sv* q, int* p) => Two(q->Get(), *p = 9);
    [GpuDeviceFunction]
    static int C_NRecvPtrW(Sv* q, int* p) => Two(*p, q->Bump());
    [GpuDeviceFunction]
    static int C_NRecvParen(Sv s) => Two((s).Get(), s.F = 9);
    [GpuDeviceFunction]
    static int C_NExtRecv(int v) => Two(v, v.AddrX() == 0 ? 1 : 2);
    [GpuDeviceFunction]
    static int C_NRefArg(int v) => Two(v, SetR(ref v));
    [GpuDeviceFunction]
    static int C_NRefArgFld(Sv s) => Two(s.F, SetR(ref s.F));
    [GpuDeviceFunction]
    static int C_NRefArgR(int v) => Two(SetR(ref v), v);
    [GpuDeviceFunction]
    static int C_NOutArg(int v) => Two(v, SetO(out v));
    [GpuDeviceFunction]
    static int C_NInArg(int v) => Two(RdIn(in v), v = 9);
    [GpuDeviceFunction]
    static int C_NInArgPlain(int v) => Two(RdIn(v), v = 9);
    [GpuDeviceFunction]
    static int C_NArgVal(int v) => Two(Id(v), v = 9);
    [GpuDeviceFunction]
    static int C_NArgValW(int v) => Two(v, Id(v = 9));
    [GpuDeviceFunction]
    static int C_NCallMem(int* p, Sv* q) => Two(p[0], BumpP(q));
    [GpuDeviceFunction]
    static int C_NCallRd(int* p, Sv* q) => Two(BumpP(q), p[0]);
    [GpuDeviceFunction]
    static int C_NCallRdW(int* p, Sv* q) => Two(Id(1), *p = 9);
    [GpuDeviceFunction]
    static int C_NMathRd(int* p, int v) => Two(Math.Max(v, 1), *p = 9);
    [GpuDeviceFunction]
    static int C_NLocFn(int v)
    {
        int Set()
        {
            v = 9;
            return 1;
        }

        return Two(v, Set());
    }

    [GpuDeviceFunction]
    static int C_NLocFnR(int v)
    {
        int Get()
        {
            return v;
        }

        return Two(Get(), v = 9);
    }

    [GpuDeviceFunction]
    static int C_NLocFnArg(int v)
    {
        int Set(ref int a)
        {
            a = 9;
            return 1;
        }

        return Two(v, Set(ref v));
    }

    [GpuDeviceFunction]
    static int C_NLam(int v)
    {
        Fd f = () =>
        {
            v = 9;
            return 1;
        };
        return Two(v, f());
    }

    [GpuDeviceFunction]
    static int C_NLamR(int v)
    {
        Fd f = () =>
        {
            return v;
        };
        return Two(f(), v = 9);
    }

    [GpuDeviceFunction]
    static int C_NDlg(int v, Fd f) => Two(v, f());
    [GpuDeviceFunction]
    static int C_NXchg(int v) => Two(v, System.Threading.Interlocked.Exchange(ref v, 9));
    // ---- object creation
    [GpuDeviceFunction]
    static int C_NInit(int v) => Two(v, TakeP(new Pt { F = (v = 9) }));
    [GpuDeviceFunction]
    static int C_NInitR(int v) => Two(TakeP(new Pt { F = v }), v = 9);
    [GpuDeviceFunction]
    static int C_NInitSet(int v) => Two(TakeP(new Pt { S = v }), v = 9);
    [GpuDeviceFunction]
    static int C_NInitNest(int v) => Two(v, new Sv { [0] = (v = 9) }.F);
    [GpuDeviceFunction]
    static int C_NWith(Pt q) => Two(TakeP(q with { G = 1 }), q.F = 9);
    [GpuDeviceFunction]
    static int C_NWithW(Pt q, int v) => Two(v, TakeP(q with { G = (v = 9) }));
    [GpuDeviceFunction]
    static int C_NCtor(int* p) => Two(p[0], new Cw(p).F);
    [GpuDeviceFunction]
    static int C_NCtorArg(int v) => Two(v, new Cw((int*)(long)(v = 9)).F);
    [GpuDeviceFunction]
    static int C_NCtorArgR(int v) => Two(new Cw((int*)(long)v).F, v = 9);
    [GpuDeviceFunction]
    static int C_NCtorRef(int v) => Two(v, new Cr(ref v).F);
    [GpuDeviceFunction]
    static int C_NNewImpl(int v)
    {
        Pt q = new()
        {
            F = (v = 9)
        };
        return Two(v, TakeP(new() { F = (v = 9) }));
    }

    // ---- writes inside the body of the called function
    [GpuDeviceFunction]
    static int F_NPtrRecv(Sv* q)
    {
        return q->Bump();
    }

    [GpuDeviceFunction]
    static int F_NRefRecv(ref Sv s)
    {
        return s.Bump();
    }

    [GpuDeviceFunction]
    static int F_NCtor(int* p)
    {
        Cw c = new Cw(p);
        return c.F;
    }

    [GpuDeviceFunction]
    static int F_NGet(Sh s)
    {
        return s.G;
    }

    [GpuDeviceFunction]
    static int F_NConv(Cv c)
    {
        int a = c;
        return a;
    }

    [GpuDeviceFunction]
    static int F_NAsgPtr(int* p)
    {
        *p = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgElem(int* p)
    {
        p[1] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgArr(int[] a)
    {
        a[1] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgArrow(Sv* q)
    {
        q->F = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgRef(ref int a)
    {
        a = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgOut(out int a)
    {
        a = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgRefFld(ref Sv s)
    {
        s.F = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgRefBuf(ref Sv s)
    {
        s.B[1] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgRefInl(ref B4 b)
    {
        b[1] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgLocal(int a)
    {
        int b = a;
        b = 9;
        a = b;
        return a;
    }

    [GpuDeviceFunction]
    static int F_NAsgRefLocal(int* p)
    {
        ref int r = ref *p;
        r = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NAsgRebound(ref int a, int* p)
    {
        a = ref *p;
        a = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NCmpPtr(int* p)
    {
        *p += 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NIncPtr(int* p)
    {
        (*p)++;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NIncRef(ref int a)
    {
        a++;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NCmpRef(ref int a)
    {
        a += 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NTupPtr(int* p)
    {
        int a;
        (p[0], a) = (9, 1);
        return a;
    }

    [GpuDeviceFunction]
    static int F_NTupRef(ref int r)
    {
        int a;
        (r, a) = (9, 1);
        return a;
    }

    [GpuDeviceFunction]
    static int F_NCoalPtr(int? * p)
    {
        *p ??= 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NCallMem(int* p)
    {
        return F_NAsgPtr(p);
    }

    [GpuDeviceFunction]
    static int F_NCallRef(ref int a)
    {
        return SetR(ref a);
    }

    [GpuDeviceFunction]
    static int F_NCallRefPtr(int* p)
    {
        return SetR(ref *p);
    }

    [GpuDeviceFunction]
    static int F_NCallOutPtr(int* p)
    {
        return SetO(out p[0]);
    }

    [GpuDeviceFunction]
    static int F_NCallRefLocal(int a)
    {
        return SetR(ref a);
    }

    [GpuDeviceFunction]
    static int F_NLocFn(int* p)
    {
        int Set()
        {
            *p = 9;
            return 1;
        }

        return Set();
    }

    [GpuDeviceFunction]
    static int F_NLocFnCap(ref int a)
    {
        int v = 0;
        int Set()
        {
            v = 9;
            return 1;
        }

        return Set() + v;
    }

    [GpuDeviceFunction]
    static int F_NLam(int* p)
    {
        Fd f = () =>
        {
            *p = 9;
            return 1;
        };
        return f();
    }

    [GpuDeviceFunction]
    static int F_NDlg(Fd f)
    {
        return f();
    }

    [GpuDeviceFunction]
    static int F_NUserOp(Ow a)
    {
        Ow b = a + a;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NUserNeg(Ow a)
    {
        Ow b = -a;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NUserInc(Ow a)
    {
        a++;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NUserCmp(Ow a)
    {
        a += a;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NSetPtr(Sx2* q)
    {
        q->V = 1;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NSetRef(ref Sv s)
    {
        s.Prop = 1;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NGetMutRef(ref Sv s)
    {
        return s.Next;
    }

    [GpuDeviceFunction]
    static int F_NGetMutPtr(Sv* s)
    {
        return s->Next;
    }

    [GpuDeviceFunction]
    static int F_NIdxSetRef(ref Sv s)
    {
        s[1] = 2;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NUsing(int* p)
    {
        using (Dw d = new Dw
        {
            P = p
        }

        )
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_NUsingDecl(int* p)
    {
        using Dw d = new Dw
        {
            P = p
        };
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NUsingExpr(Dw d)
    {
        using (d)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_NForEach(En2 e)
    {
        int s = 0;
        foreach (int x in e)
        {
            s += x;
        }

        return s;
    }

    [GpuDeviceFunction]
    static int F_NFixed(Pw w)
    {
        fixed (int* q = w)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_NDecon(Dc d)
    {
        var(a, b) = d;
        return a;
    }

    [GpuDeviceFunction]
    static int F_NDeconAsg(Dc d)
    {
        int a;
        int b;
        (a, b) = d;
        return a;
    }

    [GpuDeviceFunction]
    static int F_NDeconMut(ref Dm d)
    {
        var(a, b) = d;
        return a;
    }

    [GpuDeviceFunction]
    static int F_NPatDecon(Dc d)
    {
        return d is (1, _) ? 1 : 2;
    }

    [GpuDeviceFunction]
    static int F_NTupConv((Cv, int) t)
    {
        (int, int) u = t;
        return u.Item2;
    }

    [GpuDeviceFunction]
    static int F_NCoalConv(Cv? c)
    {
        int a = c ?? 3;
        return a;
    }

    [GpuDeviceFunction]
    static int F_NInit(int* p)
    {
        Sx2 s = new Sx2
        {
            P = p,
            V = 1
        };
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NInitFld(ref Sv s)
    {
        s = new Sv
        {
            F = 1
        };
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NWith(Sx2 s)
    {
        Sx2 t = s with
        {
            V = 1
        };
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NThrow(int a)
    {
        if (a > 0)
        {
            throw new InvalidOperationException();
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_NVolatile(Mail* m)
    {
        return m->Ready;
    }

    [GpuDeviceFunction]
    static int F_NVolatileRef(Mail* m)
    {
        return RdIn(in m->Ready);
    }

    [GpuDeviceFunction]
    static int F_NStaticCtorCall()
    {
        return Sc.Get();
    }

    [GpuDeviceFunction]
    static int F_NStaticRead()
    {
        return Sn.Q;
    }

    [GpuDeviceFunction]
    static int F_NStaticWrite()
    {
        Sn.Q = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NThisFld()
    {
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NRecA(int* p, int n)
    {
        return n > 0 ? F_NRecB(p, n - 1) : 0;
    }

    [GpuDeviceFunction]
    static int F_NRecB(int* p, int n)
    {
        *p = 99;
        return n > 0 ? F_NRecA(p, n - 1) : 0;
    }

    [GpuDeviceFunction]
    static int F_NRecC(int* p, int n)
    {
        return n > 0 ? F_NRecD(p, n - 1) : 0;
    }

    [GpuDeviceFunction]
    static int F_NRecD(int* p, int n)
    {
        return n > 0 ? F_NRecC(p, n - 1) : 1;
    }

    [GpuDeviceFunction]
    static int F_NSelf(ref int a, int n)
    {
        a = 9;
        return n > 0 ? F_NSelf(ref a, n - 1) : 0;
    }

    [GpuDeviceFunction]
    static int F_NXchg(ref int a)
    {
        return System.Threading.Interlocked.Exchange(ref a, 9);
    }

    [GpuDeviceFunction]
    static int F_NXchgPtr(int* p)
    {
        return System.Threading.Interlocked.Exchange(ref *p, 9);
    }

    [GpuDeviceFunction]
    static int F_NMath(int a)
    {
        return Math.Max(a, 1);
    }

    [GpuDeviceFunction]
    static int F_NDivRem(int a)
    {
        return Math.DivRem(a, 2, out int r) + r;
    }

    [GpuDeviceFunction]
    static int F_NDivRemPtr(int* p)
    {
        return Math.DivRem(7, 2, out *p);
    }

    [GpuDeviceFunction]
    static int F_NSpanSet(Span<int> s)
    {
        s[0] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NSpanFill(Span<int> s)
    {
        s.Fill(9);
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NSpanGet(Span<int> s)
    {
        return s[0] + s.Length;
    }

    [GpuDeviceFunction]
    static int F_NAtomic(int* p)
    {
        return Gpu.AtomicAdd(ref *p, 1);
    }

    [GpuDeviceFunction]
    static int F_NSync()
    {
        Gpu.SyncThreads();
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NUnsafeAdd(ref int a)
    {
        Unsafe.Add(ref a, 1) = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_NVecLen(System.Numerics.Vector3 v)
    {
        return (int)v.Length();
    }

    public struct Sx2
    {
        public int* P;
        public int V
        {
            get
            {
                return 1;
            }

            set
            {
                *P = 99;
            }
        }
    }

    public struct Dw : IDisposable
    {
        public int* P;
        public void Dispose()
        {
            *P = 99;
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

    public partial struct En2
    {
        public int* P;
        [GpuDeviceFunction]
        public It2 GetEnumerator()
        {
            It2 i = default;
            i.P = P;
            return i;
        }
    }

    public partial struct It2
    {
        public int* P;
        public int I;
        public int Current
        {
            get
            {
                return I;
            }
        }

        [GpuDeviceFunction]
        public bool MoveNext()
        {
            *P = 99;
            I++;
            return I < 2;
        }
    }

    public partial struct Dc
    {
        public int* P;
        [GpuDeviceFunction]
        public readonly void Deconstruct(out int a, out int b)
        {
            *P = 99;
            a = 1;
            b = 2;
        }
    }

    public partial struct Dm
    {
        public int F;
        [GpuDeviceFunction]
        public void Deconstruct(out int a, out int b)
        {
            F = 9;
            a = 1;
            b = 2;
        }
    }

    public struct Mail
    {
        public volatile int Ready;
        public int Data;
    }

    public partial struct Sc
    {
        public static int V;
        static Sc()
        {
            V = 99;
        }

        public static int Q;
        [GpuDeviceFunction]
        public static int Get() => 1;
    }

    public struct Sn
    {
        public static int Q;
    }

    [GpuDeviceFunction]
    static int C_NBodyPtrRecv(Sv* q) => Two(q->F, F_NPtrRecv(q));
    [GpuDeviceFunction]
    static int C_NBodyRefRecv(Sv s) => Two(s.F, F_NRefRecv(ref s));
    [GpuDeviceFunction]
    static int C_NBodyCtor(int* p) => Two(p[0], F_NCtor(p));
    [GpuDeviceFunction]
    static int C_NBodyGet(int* p, Sh s) => Two(p[0], F_NGet(s));
    [GpuDeviceFunction]
    static int C_NBodyConv(int* p, Cv c) => Two(p[0], F_NConv(c));
    [GpuDeviceFunction]
    static int C_NBodyRec(int* p) => Two(p[0], F_NRecA(p, 2));
    // ---- second names: an address, a handed-over reference, a pinned variable
    [GpuDeviceFunction]
    static int C_NAddrOf2(int v)
    {
        int* q = &v;
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NAddrFld(Sv s)
    {
        int* q = &s.F;
        return Two(s.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NBufAddr(Sv s)
    {
        int* q = s.B;
        return Two(s, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NRefLoc(int v)
    {
        ref int r = ref v;
        return Two(v, r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRefLocFld(Sv s)
    {
        ref int r = ref s.F;
        return Two(s.F, r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRefLocBuf(Sv s)
    {
        ref int r = ref s.B[1];
        return Two(s.B[1], r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRefLocInl(B4 b)
    {
        ref int r = ref b[1];
        return Two(b[1], r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRefLocParen(int v)
    {
        ref int r = ref (v);
        return Two(v, r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRecvAddr(Sv s)
    {
        int* q = (int*)s.Addr1();
        return Two(s.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NRecvAddrFld(Ho h)
    {
        int* q = (int*)h.S.Addr1();
        return Two(h.S.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NDlgAddr(int v)
    {
        Fa f = (ref int a) =>
        {
            fixed (int* t = &a)
            {
                return (long)t;
            }
        };
        int* q = (int*)f(ref v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NDlgParam(int v, Fa f)
    {
        int* q = (int*)f(ref v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NExtAddr(int v)
    {
        int* q = (int*)v.AddrX();
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NPassRecv(Sv s)
    {
        int* q = (int*)ViaRecv(ref s);
        return Two(s.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NEscRefLoc(int v)
    {
        int* q = (int*)AddrRl(ref v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NPinAlias(Sv s)
    {
        fixed (int* q = s)
        {
            return Two(s.F, *q = 9);
        }
    }

    [GpuDeviceFunction]
    static int C_NCapLam(int v)
    {
        Fd f = () => v;
        Fd g = f;
        return Two(v, g());
    }

    [GpuDeviceFunction]
    static int C_NInArgAddr(int v)
    {
        int* q = (int*)LkIn(v);
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NCtorAddr(int v)
    {
        Hc h = new Hc(ref v);
        return Two(v, *h.Q = 9);
    }

    [GpuDeviceFunction]
    static int C_NForEachRef(B4 b)
    {
        foreach (ref int e in b)
        {
            return Two(b[0], e = 9);
        }

        return 0;
    }

    [GpuDeviceFunction]
    static int C_NSpanInl(B4 b)
    {
        Span<int> s = b;
        return Two(b[0], s[0] = 9);
    }

    [GpuDeviceFunction]
    static int C_NPropAddr(Su s)
    {
        ref int r = ref s.R;
        return Two(s.F, r = 9);
    }

    [GpuDeviceFunction]
    static int C_NGetAddr(Ga g)
    {
        int* q = (int*)g.A;
        return Two(g.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NOpAddr(Oa a)
    {
        int* q = (int*)(long)a;
        return Two(a.F, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_NRetRef(int v)
    {
        ref int r = ref Pass(ref v);
        return Two(v, r = 9);
    }

    [GpuDeviceFunction]
    static int C_NRetRefDirect(int v)
    {
        return Two(v, Pass(ref v) = 9);
    }

    [GpuDeviceFunction]
    static int C_NStoreFld(int v)
    {
        Hp h = default;
        Keep(ref v, ref h);
        return Two(v, *h.Q = 9);
    }

    [GpuDeviceFunction]
    static int C_NNoEsc(int v)
    {
        int w = SetR(ref v);
        return Two(v, w = 9);
    }

    [GpuDeviceFunction]
    static int C_NNoEscRd(int v)
    {
        int w = RdIn(in v);
        return Two(w, v = 9);
    }

    [GpuDeviceFunction]
    static int C_NMacroRef(int v)
    {
        int r = 0;
        Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
        {
            r = Two(v, c = 9);
        });
        return r;
    }

    [GpuDeviceFunction]
    static long LkIn(in int p)
    {
        fixed (int* q = &p)
            return (long)q;
    }

    [GpuDeviceFunction]
    static ref int Pass(ref int a) => ref a;
    [GpuDeviceFunction]
    static void Keep(ref int a, ref Hp h)
    {
        fixed (int* q = &a)
        {
            h.Q = q;
        }
    }

    public struct Hp
    {
        public int* Q;
        public long L;
    }

    public struct Ho
    {
        public Sv S;
    }

    public struct Hc
    {
        public int* Q;
        public Hc(ref int a)
        {
            fixed (int* q = &a)
            {
                Q = q;
            }
        }
    }

    public struct Su
    {
        public int F;
        [UnscopedRef]
        public ref int R => ref F;
    }

    public struct Ga
    {
        public int F;
        public long A
        {
            get
            {
                fixed (int* q = &F)
                {
                    return (long)q;
                }
            }
        }
    }

    public struct Oa
    {
        public int F;
        public static explicit operator long (in Oa a)
        {
            fixed (int* q = &a.F)
            {
                return (long)q;
            }
        }
    }
}
