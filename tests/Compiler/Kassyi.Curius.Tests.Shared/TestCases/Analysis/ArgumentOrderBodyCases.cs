// Every place of a body where a write can stand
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
    static int Two((int, int) a, int b) => a.Item1 * 1000 + b;
    [GpuDeviceFunction]
    static int SetP(int* p)
    {
        *p = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int SetR(ref int a)
    {
        a = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int Id(int a) => a;
    public struct Cq
    {
        public int* P;
        public static implicit operator int (Cq c)
        {
            return *c.P;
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

    public struct Ow
    {
        public int* P;
        public static Ow operator +(Ow a, Ow b)
        {
            *a.P = 99;
            return a;
        }

        public static bool operator ==(Ow a, Ow b)
        {
            *a.P = 99;
            return true;
        }

        public static bool operator !=(Ow a, Ow b)
        {
            *a.P = 99;
            return false;
        }
    }

    public struct Cz
    {
        public int* P;
        public static implicit operator Ow(Cz c)
        {
            *c.P = 99;
            return default;
        }

        public static implicit operator Cz(Ow o)
        {
            return default;
        }
    }

    public struct Cy
    {
        public int* P;
        public static implicit operator Ow(Cy c)
        {
            return default;
        }

        public static implicit operator Cy(Ow o)
        {
            *o.P = 99;
            return default;
        }
    }

    public struct Li
    {
        public int* P;
        public int Length
        {
            get
            {
                *P = 99;
                return 2;
            }
        }

        public int this[int i]
        {
            get
            {
                return i;
            }
        }
    }

    public partial struct En3
    {
        public int* P;
        [GpuDeviceFunction]
        public It3 GetEnumerator()
        {
            *P = 99;
            return default;
        }
    }

    public partial struct It3
    {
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
            I++;
            return I < 2;
        }
    }

    public partial struct En4
    {
        public int* P;
        [GpuDeviceFunction]
        public It4 GetEnumerator()
        {
            It4 i = default;
            i.P = P;
            return i;
        }
    }

    public partial struct It4
    {
        public int* P;
        public int I;
        public int Current
        {
            get
            {
                *P = 99;
                return I;
            }
        }

        [GpuDeviceFunction]
        public bool MoveNext()
        {
            I++;
            return I < 2;
        }
    }

    public partial struct En5
    {
        public int* P;
        [GpuDeviceFunction]
        public It5 GetEnumerator()
        {
            It5 i = default;
            i.P = P;
            return i;
        }
    }

    public partial struct It5 : IDisposable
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
            I++;
            return I < 2;
        }

        [GpuDeviceFunction]
        public void Dispose()
        {
            *P = 99;
        }
    }

    public partial struct En6
    {
        public int* P;
        [GpuDeviceFunction]
        public It6 GetEnumerator()
        {
            It6 i = default;
            i.P = P;
            return i;
        }
    }

    public partial struct It6
    {
        public int* P;
        public int I;
        public Cv Current
        {
            get
            {
                Cv c = default;
                c.P = P;
                return c;
            }
        }

        [GpuDeviceFunction]
        public bool MoveNext()
        {
            I++;
            return I < 2;
        }
    }

    public partial struct En7
    {
        public int* P;
        [GpuDeviceFunction]
        public It7 GetEnumerator()
        {
            It7 i = default;
            i.P = P;
            return i;
        }
    }

    public partial struct It7
    {
        public int* P;
        public int I;
        public Dc7 Current
        {
            get
            {
                Dc7 c = default;
                c.P = P;
                return c;
            }
        }

        [GpuDeviceFunction]
        public bool MoveNext()
        {
            I++;
            return I < 2;
        }
    }

    public partial struct Dc7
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

    public partial struct Sv
    {
        public int F;
        public int G;
        [GpuDeviceFunction]
        public int Bump()
        {
            F = 9;
            return 1;
        }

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
    }

    public struct Ho
    {
        public Sv S;
        public int* Q;
    }

    public struct Sp
    {
        public static int Q;
        public static int W
        {
            get
            {
                return Q;
            }

            set
            {
                Q = value;
            }
        }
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

        public static Tb operator &(Tb a, Tb b)
        {
            return a;
        }

        public static Tb operator !(Tb a)
        {
            *a.P = 99;
            return a;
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

        public int this[int i]
        {
            get
            {
                *P = 99;
                return i;
            }

            set
            {
                *P = value;
            }
        }
    }

    public delegate int Fd();
    // ---- where in a body the write is
    [GpuDeviceFunction]
    static int F_MBinR(int* p) => 1 + SetP(p);
    [GpuDeviceFunction]
    static int F_MBinL(int* p) => SetP(p) + 1;
    [GpuDeviceFunction]
    static int F_MBinChainL(int* p) => SetP(p) + 1 + 2;
    [GpuDeviceFunction]
    static int F_MBinChainM(int* p) => 1 + SetP(p) + 2;
    [GpuDeviceFunction]
    static int F_MBinChainR(int* p) => 1 + 2 * SetP(p);
    [GpuDeviceFunction]
    static int F_MArg(int* p) => Id(SetP(p));
    [GpuDeviceFunction]
    static int F_MCond(int* p, bool c) => c ? SetP(p) : 0;
    [GpuDeviceFunction]
    static int F_MCondElse(int* p, bool c) => c ? 0 : SetP(p);
    [GpuDeviceFunction]
    static int F_MCondTest(int* p) => SetP(p) > 0 ? 1 : 0;
    [GpuDeviceFunction]
    static int F_MIf(int* p, bool c)
    {
        if (c)
        {
            *p = 9;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MElse(int* p, bool c)
    {
        if (c)
        {
            return 0;
        }
        else
        {
            *p = 9;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MFor(int* p)
    {
        for (int i = 0; i < 2; i++)
        {
            p[i] = 9;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MForInit(int* p)
    {
        for (int i = SetP(p); i < 2; i++)
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MForInc(int* p)
    {
        for (int i = 0; i < 2; i += SetP(p))
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MWhile(int* p)
    {
        int i = 0;
        while (i < 2)
        {
            p[i] = 9;
            i++;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MDo(int* p)
    {
        int i = 0;
        do
        {
            p[i] = 9;
            i++;
        }
        while (i < 2);
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MSwitch(int* p, int a)
    {
        switch (a)
        {
            case 1:
                *p = 9;
                break;
            default:
                break;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MSwitchExpr(int* p, int a) => a switch
    {
        1 => SetP(p),
        _ => 0
    };
    [GpuDeviceFunction]
    static int F_MSwitchWhen(int* p, int a) => a switch
    {
        1 when SetP(p) > 0 => 1,
        _ => 0
    };
    [GpuDeviceFunction]
    static int F_MReturn(int* p)
    {
        return SetP(p);
    }

    [GpuDeviceFunction]
    static int F_MLocalInit(int* p)
    {
        int a = SetP(p);
        return a;
    }

    [GpuDeviceFunction]
    static int F_MAndR(int* p, bool c) => c && SetP(p) > 0 ? 1 : 0;
    [GpuDeviceFunction]
    static int F_MCoalR(int* p, int? n) => n ?? SetP(p);
    [GpuDeviceFunction]
    static int F_MTuple(int* p)
    {
        var t = (SetP(p), 1);
        return t.Item2;
    }

    [GpuDeviceFunction]
    static int F_MCast(int* p) => (int)(long)SetP(p);
    [GpuDeviceFunction]
    static int F_MParen(int* p) => (SetP(p));
    [GpuDeviceFunction]
    static int F_MNeg(int* p) => -SetP(p);
    [GpuDeviceFunction]
    static int F_MIdx(int* p) => p[SetP(p)];
    [GpuDeviceFunction]
    static int F_MAsgRight(int* p)
    {
        int a;
        a = SetP(p);
        return a;
    }

    [GpuDeviceFunction]
    static int F_MCmpRight(int* p)
    {
        int a = 0;
        a += SetP(p);
        return a;
    }

    [GpuDeviceFunction]
    static int F_MInitArg(int* p)
    {
        Sv s = new Sv
        {
            F = SetP(p)
        };
        return s.F;
    }

    [GpuDeviceFunction]
    static int F_MIsPat(int* p) => SetP(p)is 1 ? 1 : 0;
    [GpuDeviceFunction]
    static int F_MUnsafe(int* p)
    {
        unsafe
        {
            *p = 9;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MChecked(int* p)
    {
        checked
        {
            *p = 9;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MTry(int* p)
    {
        try
        {
            *p = 9;
        }
        finally
        {
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MFinally(int* p)
    {
        try
        {
        }
        finally
        {
            *p = 9;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MNested(int* p)
    {
        {
            {
                *p = 9;
            }
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MThrowArg(int* p, int a)
    {
        if (a > 0)
        {
            throw new System.Runtime.InteropServices.COMException("m", SetP(p));
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MFixedBody(int[] a)
    {
        fixed (int* q = a)
        {
            *q = 9;
        }

        return 1;
    }

    // ---- targets
    [GpuDeviceFunction]
    static int F_MAsgStatic()
    {
        Sp.Q = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAsgStaticProp()
    {
        Sp.W = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAsgHoPtr(Ho h)
    {
        *h.Q = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAsgHoPtrEl(Ho h)
    {
        h.Q[1] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAsgRefNested(ref Ho h)
    {
        h.S.F = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAsgRefProp(ref Sv s)
    {
        s.Prop = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAsgParen(int* p)
    {
        (*p) = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAsgTupRefFld(ref Sv s)
    {
        int a;
        (s.F, a) = (9, 1);
        return a;
    }

    [GpuDeviceFunction]
    static int F_MAsgOutDecl(int* p)
    {
        Math.DivRem(7, 2, out p[1]);
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MRefLocalPtr(int* p)
    {
        ref int r = ref p[1];
        r++;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MRefLocalRef(ref int a)
    {
        ref int r = ref a;
        r = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MRefReturn(int* p)
    {
        Pass(ref *p) = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static ref int Pass(ref int a) => ref a;
    [GpuDeviceFunction]
    static int F_MThisFld(Sv s)
    {
        return s.Bump();
    }

    [GpuDeviceFunction]
    static int F_MRecvRefNext(ref Sv s)
    {
        return s.Next;
    }

    [GpuDeviceFunction]
    static int F_MRecvHo(ref Ho h)
    {
        return h.S.Bump();
    }

    [GpuDeviceFunction]
    static int F_MRecvPtrHo(Ho* h)
    {
        return h->S.Bump();
    }

    [GpuDeviceFunction]
    static int F_MLocRec(int* p)
    {
        int v = 0;
        int L(ref int a, int* q, int n)
        {
            a = 9;
            return n > 0 ? L(ref *q, q, n - 1) : 0;
        }

        return L(ref v, p, 1);
    }

    [GpuDeviceFunction]
    static int F_MLocFnRef(int* p)
    {
        int L(ref int a)
        {
            a = 9;
            return 1;
        }

        return L(ref *p);
    }

    // ---- user code that the syntax does not name
    [GpuDeviceFunction]
    static int F_MCmpInConv(Cz z, Ow o)
    {
        z += o;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MCmpOutConv(Cy z, Ow o)
    {
        z += o;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MImplIdx(Li q) => q[^1];
    [GpuDeviceFunction]
    static int F_MTupEq((Ow, int) a, (Ow, int) b) => a == b ? 1 : 0;
    [GpuDeviceFunction]
    static int F_MForEachGet(En3 e)
    {
        int s = 0;
        foreach (int x in e)
        {
            s += x;
        }

        return s;
    }

    [GpuDeviceFunction]
    static int F_MForEachCur(En4 e)
    {
        int s = 0;
        foreach (int x in e)
        {
            s += x;
        }

        return s;
    }

    [GpuDeviceFunction]
    static int F_MForEachDisp(En5 e)
    {
        int s = 0;
        foreach (int x in e)
        {
            s += x;
        }

        return s;
    }

    [GpuDeviceFunction]
    static int F_MForEachConv(En6 e)
    {
        int s = 0;
        foreach (int x in e)
        {
            s += x;
        }

        return s;
    }

    [GpuDeviceFunction]
    static int F_MForEachDecon(En7 e)
    {
        int s = 0;
        foreach (var(a, b)in e)
        {
            s += a;
        }

        return s;
    }

    [GpuDeviceFunction]
    static int F_MForEachBody(int* p, Span<int> e)
    {
        foreach (int x in e)
        {
            *p = x;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MNot(Tb a)
    {
        Tb b = !a;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MAndTest(Tb a, Tb b)
    {
        Tb c = a && b;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MWhileTest(Tb a)
    {
        while (a)
        {
            break;
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int F_MIdxGet(Sh s) => s[1];
    [GpuDeviceFunction]
    static int F_MIdxSet(Sh s)
    {
        s[1] = 2;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MIdxCmp(Sh s)
    {
        s[1] += 2;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MGetPtr(Sh* s) => s->G;
    [GpuDeviceFunction]
    static int F_MCoalAsg(Cv? c, int* p)
    {
        int? a = null;
        a ??= SetP(p);
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MNullConv(Cv? c)
    {
        int? a = c;
        return 1;
    }

    [GpuDeviceFunction]
    static int F_MConvArg(Cv c) => Id(c);
    [GpuDeviceFunction]
    static int F_MConvRet(Cv c)
    {
        return c;
    }

    [GpuDeviceFunction]
    static int F_MConvCast(Cv c) => (int)c;
    [GpuDeviceFunction]
    static int F_MConvBin(Cv c) => c + 1;
    [GpuDeviceFunction]
    static int F_MDlgLocal(int* p)
    {
        Fd f = () =>
        {
            *p = 9;
            return 1;
        };
        Fd g = f;
        return g();
    }

    [GpuDeviceFunction]
    static int F_MLamArg(int* p)
    {
        return Run(() =>
        {
            *p = 9;
            return 1;
        });
    }

    [GpuDeviceFunction]
    static int Run(Fd f) => f();
    // ---- callers: a value read that only a user conversion or a tuple conversion makes
    [GpuDeviceFunction]
    static int C_MTupConvRd(int* p, (Cq, int) t) => Two(t, *p = 9);
    [GpuDeviceFunction]
    static int C_MTupConvWr(int* p, (Cv, int) t) => Two(p[0], Two(t, 1));
    [GpuDeviceFunction]
    static int C_MStaticRd(int v) => Two(Sp.Q, SetQ());
    [GpuDeviceFunction]
    static int C_MStaticPropRd(int v) => Two(Sp.W, SetQ());
    [GpuDeviceFunction]
    static int SetQ()
    {
        Sp.Q = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int C_MRefParamRd(ref int r, int* p) => Two(r, *p = 9);
    [GpuDeviceFunction]
    static int C_MRefParamWr(ref int r, int* p) => Two(p[0], r = 9);
    [GpuDeviceFunction]
    static int C_MAliasRd(int v)
    {
        int* q = &v;
        return Two(v, *q = 9);
    }

    [GpuDeviceFunction]
    static int C_MAliasWr(int v)
    {
        int* q = &v;
        return Two(*q, v = 9);
    }

    [GpuDeviceFunction]
    static int C_MAliasFldRd(Sv s)
    {
        Sv* q = &s;
        return Two(s.F, q->F = 9);
    }

    [GpuDeviceFunction]
    static int C_MAliasFldWr(Sv s)
    {
        Sv* q = &s;
        return Two(q->F, s.F = 9);
    }

    [GpuDeviceFunction]
    static int C_MThisRd(Sv s, int* p) => Two(s.F, *p = 9);
    [GpuDeviceFunction]
    static int C_MCallWr(int* p) => Two(p[0], F_MBinR(p));
}
