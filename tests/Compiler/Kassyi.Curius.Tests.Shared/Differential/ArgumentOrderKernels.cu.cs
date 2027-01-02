#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;
public enum VariableOrderForm
{
    WriteThenRead,
    WriteThenWrite,
    CompoundOfItsOwnWrite,
    ReadThenPostfixIncrement,
    ReadThenPrefixIncrement,
    ThisByValueThenFieldWrite,
    ReadThenParenthesizedWrite,
    ReadThenNestedWrite,
    ReboundTarget,
    ReboundRefArgument,
    ConditionWriteThenRefConditional,
    FieldThenMutatingGetter,
    GetterThenFieldWrite,
    MethodThenFieldWrite,
    ReadThenRefArgument,
    ReadThenOutArgument,
    OutVariableThenRead,
    InArgumentThenWrite,
    ReadThenWriteInInitializer,
    WithExpressionThenFieldWrite,
    ReadThenLocalFunction,
    ReadThenLambda,
    ConditionalReadThenWrite,
    NegatedReadThenWrite,
    IndexThenWrite,
    PointerOffsetThenWrite,
    TupleItemThenWrite,
    WriteThenCondition,
    ReadThenWriteInIndex,
    FieldThenWholeStructWrite,
    ReadThenConstructorRefArgument,
    FieldThenMutatingMethod,
    IndexerThenFieldWrite,
    IndexerArgumentThenWrite,
    RefConditionalThenWrite,
    PointerMovedInValue,
    PointerMovedAfterRefArgument,
    PointerMovedInElementRead,
    SpanMovedAfterElementRead,
    ReadThenConstructorArgument,
    ConditionalElementThenWrite,
    WriteThenConditionalElement
}

public enum AliasOrderForm
{
    FixedBufferPointer,
    RefLocal,
    AddressFromReceiver,
    RefLocalOfField,
    InlineArrayElement,
    AddressFromDelegate,
    AddressFromExtensionReceiver,
    AddressFromReceiverInCallee,
    AddressFromRefLocalInCallee,
    AddressFromPinnableReference,
    FixedBufferElement,
    AddressAsLong,
    ReceiverThroughPointer,
    ReceiverThroughRef,
    AddressReturned,
    AddressInReturnedStruct,
    AddressInRefStruct,
    AddressThroughPointer,
    AddressFromRecursiveCallee,
    AddressFromMutuallyRecursiveCallees
}

public enum CalleeWriteOrderForm
{
    Constructor,
    Getter,
    Conversion,
    MutualRecursionWriterLast,
    MutualRecursionWriterFirst,
    ExtensionPinnableReference,
    RefPropertyInValue,
    RefPropertyAssignment,
    RefPropertyAsRefArgument,
    RefPropertyIncrement,
    OperatorFalse,
    ConversionOfInArgument,
    GetterArgument,
    UsingStatement,
    UsingDeclaration,
    Lambda,
    LocalFunctionRefArgument,
    LibraryOutArgument,
    RightOperand,
    RightOperandOfAnd,
    RefPropertyCompound,
    RefPropertyParenthesized,
    RefPropertyInTuple,
    OperatorTrue,
    Setter,
    OperatorTrueArgument,
    ArrowGetterArgument,
    TupleConversion,
    ConversionOfConstant,
    TupleCastInIndex,
    TupleCastInAssignmentIndex,
    TupleCastInArgument,
    PinningExtensionBesidePrivateMethod,
    FixedWithPinningExtensionBesidePrivateMethod
}

public enum ForUnrollOrderForm
{
    BothByLambdaParameter,
    VariableThenParameterWrite,
    VariableMinusParameterWrite,
    VariableIndexParameterWrite,
    ParameterThenVariableWrite,
    ParameterMinusVariableWrite,
    ParameterIndexVariableWrite,
    VariableThenRefArgument,
    ParameterThenVariableIncrement,
    FieldThenParameterWrite,
    NestedMacroWrite,
    AddressFromTheParameter
}

public static unsafe partial class ArgumentOrderKernels
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;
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
    static int TwoR(ref int a, int b) => a * 1000 + b;
    public unsafe partial struct Sv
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

        [GpuDeviceFunction]
        public int Self() => TakeS(this, F = 9);
        [GpuDeviceFunction]
        public long Addr3()
        {
            fixed (int* q = &F)
            {
                return (long)q;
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
    }

    [GpuDeviceFunction]
    static int TakeS(Sv s, int b) => s.F * 1000 + b;
    [GpuDeviceFunction]
    static int TakeB(Sv s, int b) => s.B[0] * 1000 + b;
    public partial struct Pt
    {
        public int F;
        public int G;
        public Pt(int f)
        {
            F = f;
            G = 0;
        }

        public Pt(ref int f)
        {
            F = 1;
            G = 0;
            f = 9;
        }
    }

    [GpuDeviceFunction]
    static int TakeP(Pt q) => q.F;
    [GpuDeviceFunction]
    static int Se(int[] o)
    {
        o[1] = 7;
        return 1;
    }

    [GpuDeviceFunction]
    static int ArrB(int a, int[] b) => a + b[0];
    [GpuDeviceFunction]
    static int ArrA(int[] b, int a) => a + b[0];
    [GpuDeviceFunction]
    static int RdP(int* p) => p[6];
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

    public unsafe partial struct Cq
    {
        public int* P;
        public static implicit operator int (Cq c)
        {
            return *c.P;
        }
    }

    public unsafe partial struct Shr
    {
        public int* P;
        public int R
        {
            get
            {
                return *P;
            }
        }
    }

    [GpuDeviceFunction]
    static int SetP(int* p)
    {
        *p = 99;
        return 1;
    }

    [GpuDeviceFunction]
    static int TIn(in int a) => a;
    public unsafe partial struct Wv
    {
        public int* P;
        public ref int Value => ref *P;
    }

    public unsafe partial struct Tb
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

    public unsafe partial struct Cv
    {
        public int* P;
        public static implicit operator int (Cv c)
        {
            *c.P = 99;
            return 1;
        }
    }

    public unsafe partial struct Sh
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

    public unsafe partial struct Sx
    {
        public int* P;
        public int V
        {
            get
            {
                return 0;
            }

            set
            {
                *P = 99;
            }
        }
    }

    public unsafe partial struct Dw : IDisposable
    {
        public int* P;
        [GpuDeviceFunction]
        public void Dispose()
        {
            *P = 99;
        }
    }

    public unsafe partial struct Hp
    {
        public int* Q;
    }

    public delegate int Fd();

    public partial struct Sf
    {
        public int F;
    }

    [System.Runtime.CompilerServices.InlineArray(4)]
    public partial struct B4
    {
        public int E0;
    }

    [GpuDeviceFunction]
    static int TakeI(B4 b, int c) => b[0] * 1000 + c;
    public delegate long Fa(ref int a);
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
    static long AddrL(ref int a)
    {
        fixed (int* q = &a)
        {
            return (long)q;
        }
    }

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

        fixed (int* q = &a)
        {
            return (long)q;
        }
    }

    [GpuDeviceFunction]
    static long AddrMb(ref int a, int n)
    {
        return AddrMa(ref a, n);
    }

    public unsafe partial struct Wc
    {
        public int F;
        public Wc(int* p)
        {
            *p = 99;
            F = 1;
        }
    }

    [GpuDeviceFunction]
    static int MkW(int* p)
    {
        Wc w = new Wc(p);
        return w.F;
    }

    public unsafe partial struct Sg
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

    [GpuDeviceFunction]
    static int RdG(int* p)
    {
        Sg s = default;
        s.P = p;
        return s.G;
    }

    public unsafe partial struct Cw
    {
        public int* P;
        public static implicit operator int (Cw c)
        {
            *c.P = 99;
            return 1;
        }
    }

    [GpuDeviceFunction]
    static int CvB(int* p)
    {
        Cw c = default;
        c.P = p;
        int r = c;
        return r;
    }

    [GpuDeviceFunction]
    static int Ra(int* p, int n)
    {
        if (n > 0)
        {
            return Rb(p, n - 1);
        }

        *p = 99;
        return 1;
    }

    [GpuDeviceFunction]
    static int Rb(int* p, int n)
    {
        if (n > 0)
        {
            return Ra(p, n - 1);
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int Rd(int* p, int n)
    {
        if (n > 0)
        {
            return Rc(p, n - 1);
        }

        return 1;
    }

    [GpuDeviceFunction]
    static int Rc(int* p, int n)
    {
        if (n > 0)
        {
            return Rd(p, n - 1);
        }

        *p = 99;
        return 1;
    }

    public unsafe partial struct Pw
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

    [GpuDeviceFunction]
    static int FixW(int* p)
    {
        Pw w = default;
        w.P = p;
        fixed (int* q = w)
        {
        }

        return 1;
    }

    public partial struct Su
    {
        public int F;
        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int R => ref F;
    }

    [GpuDeviceFunction]
    static int WrV(Wv w)
    {
        w.Value = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int WrA(Wv w)
    {
        return SetR(ref w.Value);
    }

    [GpuDeviceFunction]
    static int WrI(Wv w)
    {
        w.Value++;
        return 1;
    }

    public unsafe partial struct Tm
    {
        public int V;
        public int* P;
        [GpuOperatorMacro(typeof(ArgumentOrderKernels), nameof(AndTm))]
        public static Tm operator &(Tm a, Tm b)
        {
            Tm r = default;
            r.V = a.V + b.V;
            return r;
        }

        [GpuOperatorMacro(typeof(ArgumentOrderKernels), nameof(OrTm))]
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

    [GpuDeviceFunction]
    static int FnBUsing(int* p)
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
    static int FnBUsingDecl(int* p)
    {
        using Dw d = new Dw
        {
            P = p
        };
        return 1;
    }

    [GpuDeviceFunction]
    static int FnBLambda(int* p)
    {
        Fd f = () =>
        {
            *p = 99;
            return 1;
        };
        return f();
    }

    [GpuDeviceFunction]
    static int FnBLocFn(int* p)
    {
        int L(ref int a)
        {
            a = 99;
            return 1;
        }

        return L(ref *p);
    }

    [GpuDeviceFunction]
    static int FnBDivRem(int* p, int left, int right)
    {
        return Math.DivRem(left, right, out *p);
    }

    [GpuDeviceFunction]
    static int FnBBinary(int* p)
    {
        return 1 + SetP(p);
    }

    [GpuDeviceFunction]
    static int FnBAnd(int* p)
    {
        return p[1] > 0 && SetP(p) > 0 ? 1 : 0;
    }

    [GpuDeviceFunction]
    static int FnRefMemberCmp(int* p)
    {
        Wv w = default;
        w.P = p;
        w.Value += 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int FnRefMemberPar(int* p)
    {
        Wv w = default;
        w.P = p;
        (w.Value) = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static int FnRefMemberTup(int* p)
    {
        Wv w = default;
        w.P = p;
        int a;
        (w.Value, a) = (9, 1);
        return a;
    }

    [GpuDeviceFunction]
    static int FnImplicitTrue(int* p)
    {
        Tb f = default;
        f.P = p;
        if (f)
        {
            return 1;
        }

        return 2;
    }

    [GpuDeviceFunction]
    static int FnImplicitSet(int* p)
    {
        Sx s = default;
        s.P = p;
        s.V = 1;
        return 1;
    }

    [GpuDeviceFunction]
    static int FnOperatorTup(int* p)
    {
        Cv c = default;
        c.P = p;
        (Cv, int) t = (c, 1);
        int u;
        int k;
        (u, k) = t;
        return u;
    }

    public unsafe partial struct Ci
    {
        public static int* Q;
        public int V;
        public static implicit operator Ci(int v)
        {
            Ci c = default;
            c.V = v;
            return c;
        }
    }

    [GpuDeviceFunction]
    static int TwoI(int a, Ci b) => a * 1000 + b.V;
    public unsafe partial struct NPinPriv
    {
        public int* P;
        [GpuDeviceFunction]
        private ref int GetPinnableReference()
        {
            P[0] = 77;
            return ref P[2];
        }
    }

    [GpuDeviceFunction]
    public static ref int GetPinnableReference(this NPinPriv s)
    {
        s.P[0] = 99;
        return ref s.P[1];
    }

    public unsafe partial struct NPinBodyPriv
    {
        public int* P;
        [GpuDeviceFunction]
        private ref int GetPinnableReference()
        {
            return ref P[2];
        }
    }

    [GpuDeviceFunction]
    public static ref int GetPinnableReference(this NPinBodyPriv s)
    {
        s.P[0] = 99;
        return ref s.P[1];
    }

    [GpuDeviceFunction]
    static int FnPinBodyPriv(NPinBodyPriv s)
    {
        fixed (int* q = s)
        {
            return 1;
        }
    }

    [GpuKernel]
    public static void VariableOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)VariableOrderForm.WriteThenRead:
            {
                int v = x;
                o[0] = Two(v = 9, v);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.WriteThenWrite:
            {
                int v = x;
                o[0] = Two(v = 1, v = 2);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.CompoundOfItsOwnWrite:
            {
                int v = x;
                v += (v = 9);
                o[0] = v;
                o[1] = 1;
                break;
            }

            case (int)VariableOrderForm.ReadThenPostfixIncrement:
            {
                int v = x;
                o[0] = Two(v, v++);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ReadThenPrefixIncrement:
            {
                int v = x;
                o[0] = Two(v, ++v);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ThisByValueThenFieldWrite:
            {
                Sv s = default;
                s.F = x;
                o[0] = s.Self();
                o[1] = s.F;
                break;
            }

            case (int)VariableOrderForm.ReadThenParenthesizedWrite:
            {
                int v = x;
                o[0] = Two(v, (v) = 9);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ReadThenNestedWrite:
            {
                int v = x;
                int w = 0;
                o[0] = Two(v, w = (v = 9));
                o[1] = v + w;
                break;
            }

            case (int)VariableOrderForm.ReboundTarget:
            {
                int a0 = x, a1 = x + 1;
                ref int r = ref a0;
                r = (r = ref a1) + 1;
                o[0] = a0;
                o[1] = a1;
                break;
            }

            case (int)VariableOrderForm.ReboundRefArgument:
            {
                int a0 = x, a1 = x + 1;
                ref int r = ref a0;
                o[0] = TwoR(ref r, (r = ref a1));
                o[1] = r;
                break;
            }

            case (int)VariableOrderForm.ConditionWriteThenRefConditional:
            {
                int a = x, b = x + 1;
                int c = x;
                o[0] = Two(c = 0, (c > 0 ? ref a : ref b) = 9);
                o[1] = a * 100 + b;
                break;
            }

            case (int)VariableOrderForm.FieldThenMutatingGetter:
            {
                Sv s = default;
                s.F = x;
                o[0] = Two(s.F, s.Next);
                o[1] = s.F;
                break;
            }

            case (int)VariableOrderForm.GetterThenFieldWrite:
            {
                Sv s = default;
                s.F = x;
                o[0] = Two(s.Prop, s.F = 9);
                o[1] = s.F;
                break;
            }

            case (int)VariableOrderForm.MethodThenFieldWrite:
            {
                Sv s = default;
                s.F = x;
                o[0] = Two(s.Get(), s.F = 9);
                o[1] = s.F;
                break;
            }

            case (int)VariableOrderForm.ReadThenRefArgument:
            {
                int v = x;
                o[0] = Two(v, SetR(ref v));
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ReadThenOutArgument:
            {
                int v = x;
                o[0] = Two(v, SetO(out v));
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.OutVariableThenRead:
            {
                o[0] = Two(SetO(out int y), y);
                o[1] = y;
                break;
            }

            case (int)VariableOrderForm.InArgumentThenWrite:
            {
                int v = x;
                o[0] = Two(RdIn(in v), v = 9);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ReadThenWriteInInitializer:
            {
                int v = x;
                o[0] = Two(v, TakeP(new Pt { F = (v = 9) }));
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.WithExpressionThenFieldWrite:
            {
                Pt q = default;
                q.F = x;
                o[0] = Two(TakeP(q with { G = 1 }), q.F = 9);
                o[1] = q.F;
                break;
            }

            case (int)VariableOrderForm.ReadThenLocalFunction:
            {
                int v = x;
                int L()
                {
                    v = 9;
                    return 1;
                }

                o[0] = Two(v, L());
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ReadThenLambda:
            {
                int v = x;
                Func<int> f = () =>
                {
                    v = 9;
                    return 1;
                };
                o[0] = Two(v, f());
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ConditionalReadThenWrite:
            {
                int v = x;
                o[0] = Two(x > 1 ? v : 0, v = 9);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.NegatedReadThenWrite:
            {
                int v = x;
                o[0] = Two(-v, v = 9);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.IndexThenWrite:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                int v = x;
                o[0] = Two(p[v], v = 1);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.PointerOffsetThenWrite:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                int v = x;
                o[0] = Two(*(p + v), v = 1);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.TupleItemThenWrite:
            {
                int v = x;
                o[0] = Two((v, 1).Item1, v = 9);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.WriteThenCondition:
            {
                int v = x;
                o[0] = Two(v = 0, v > 0 ? 1 : 2);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ReadThenWriteInIndex:
            {
                Sv s = default;
                s.F = x;
                int j = x;
                o[0] = Two(j, s.B[j = 1] = 9);
                o[1] = j;
                break;
            }

            case (int)VariableOrderForm.FieldThenWholeStructWrite:
            {
                Sv s = default;
                s.F = x;
                Sv t = default;
                t.F = 9;
                o[0] = Two(s.F, (s = t).F);
                o[1] = s.F;
                break;
            }

            case (int)VariableOrderForm.ReadThenConstructorRefArgument:
            {
                int v = x;
                o[0] = Two(v, new Pt(ref v).F);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.FieldThenMutatingMethod:
            {
                Sv s = default;
                s.F = x;
                o[0] = Two(s.F, s.Bump());
                o[1] = s.F;
                break;
            }

            case (int)VariableOrderForm.IndexerThenFieldWrite:
            {
                Sv s = default;
                s.F = x;
                o[0] = Two(s[1], s.F = 9);
                o[1] = s.F;
                break;
            }

            case (int)VariableOrderForm.IndexerArgumentThenWrite:
            {
                Sv s = default;
                s.F = x;
                int j = x;
                o[0] = Two(s[j], j = 3);
                o[1] = j;
                break;
            }

            case (int)VariableOrderForm.RefConditionalThenWrite:
            {
                int v = x;
                int w = 3;
                o[0] = Two((x > 1 ? ref v : ref w), v = 9);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.PointerMovedInValue:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                int* q = p;
                *q = *(q = p + 1) + 6;
                o[0] = p[0];
                o[1] = p[1];
                break;
            }

            case (int)VariableOrderForm.PointerMovedAfterRefArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                int* q = p;
                o[0] = TwoR(ref *q, *(q = p + 1));
                o[1] = *q;
                break;
            }

            case (int)VariableOrderForm.PointerMovedInElementRead:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                int* q = p;
                q[0] = (q = p + 1)[0] + 6;
                o[0] = p[0];
                o[1] = p[1];
                break;
            }

            case (int)VariableOrderForm.SpanMovedAfterElementRead:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                Span<int> w = new Span<int>(p, 1);
                Span<int> u = new Span<int>(p + 3, 1);
                o[0] = Two(w[0], (w = u)[0]);
                o[1] = w[0];
                break;
            }

            case (int)VariableOrderForm.ReadThenConstructorArgument:
            {
                int v = x;
                o[0] = Two(v, new Pt(v = 9).F);
                o[1] = v;
                break;
            }

            case (int)VariableOrderForm.ConditionalElementThenWrite:
            {
                o[1] = 5;
                o[0] = Two(o?[1] ?? 3, o[1] = 9);
                break;
            }

            case (int)VariableOrderForm.WriteThenConditionalElement:
            {
                o[1] = 5;
                o[0] = Two(o[1] = 9, o?[1] ?? 3);
                break;
            }
        }
    }

    [GpuKernel]
    public static void AliasOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)AliasOrderForm.FixedBufferPointer:
            {
                Sv s = default;
                s.F = x;
                s.B[0] = x;
                int* q = s.B;
                o[0] = TakeB(s, *q = 9);
                o[1] = s.B[0];
                break;
            }

            case (int)AliasOrderForm.RefLocal:
            {
                int v = x;
                ref int r = ref v;
                o[0] = Two(v, r = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressFromReceiver:
            {
                Sv s = default;
                s.F = x;
                int* q = (int*)s.Addr3();
                o[0] = Two(s.F, *q = 9);
                o[1] = s.F;
                break;
            }

            case (int)AliasOrderForm.RefLocalOfField:
            {
                Sv s = default;
                s.F = x;
                ref int r = ref s.F;
                o[0] = Two(s.F, r = 9);
                o[1] = s.F;
                break;
            }

            case (int)AliasOrderForm.InlineArrayElement:
            {
                B4 b = default;
                b[0] = x;
                o[0] = TakeI(b, b[0] = 9);
                o[1] = b[0];
                break;
            }

            case (int)AliasOrderForm.AddressFromDelegate:
            {
                int v = x;
                Fa f = (ref int a) =>
                {
                    fixed (int* t = &a)
                    {
                        return (long)t;
                    }
                };
                int* q = (int*)f(ref v);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressFromExtensionReceiver:
            {
                int v = x;
                int* q = (int*)v.AddrX();
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressFromReceiverInCallee:
            {
                Sv s = default;
                s.F = x;
                int* q = (int*)ViaRecv(ref s);
                o[0] = Two(s.F, *q = 9);
                o[1] = s.F;
                break;
            }

            case (int)AliasOrderForm.AddressFromRefLocalInCallee:
            {
                int v = x;
                int* q = (int*)AddrRl(ref v);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressFromPinnableReference:
            {
                Sv s = default;
                s.F = x;
                fixed (int* q = s)
                {
                    o[0] = Two(s.F, *q = 9);
                }

                o[1] = s.F;
                break;
            }

            case (int)AliasOrderForm.FixedBufferElement:
            {
                Sv s = default;
                s.F = x;
                s.B[0] = x;
                o[0] = TakeB(s, s.B[0] = 9);
                o[1] = s.B[0];
                break;
            }

            case (int)AliasOrderForm.AddressAsLong:
            {
                int v = x;
                int* q = (int*)AddrL(ref v);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.ReceiverThroughPointer:
            {
                Sv s = default;
                s.F = x;
                Sv* q = &s;
                o[0] = Two(q->F, BumpP(q));
                o[1] = s.F;
                break;
            }

            case (int)AliasOrderForm.ReceiverThroughRef:
            {
                Sv s = default;
                s.F = x;
                o[0] = Two(s.F, BumpR(ref s));
                o[1] = s.F;
                break;
            }

            case (int)AliasOrderForm.AddressReturned:
            {
                int v = x;
                int* q = AddrP(ref v);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressInReturnedStruct:
            {
                int v = x;
                int* q = AddrS(ref v).Q;
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressInRefStruct:
            {
                int v = x;
                Hp h = default;
                AddrF(ref v, ref h);
                o[0] = Two(v, *h.Q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressThroughPointer:
            {
                int v = x;
                int* q = null;
                AddrD(ref v, &q);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressFromRecursiveCallee:
            {
                int v = x;
                int* q = (int*)AddrRec(ref v, 2);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)AliasOrderForm.AddressFromMutuallyRecursiveCallees:
            {
                int v = x;
                int* q = (int*)AddrMa(ref v, 2);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }
        }
    }

    [GpuKernel]
    public static void CalleeWriteOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)CalleeWriteOrderForm.Constructor:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                o[0] = Two(p[0], MkW(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.Getter:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                o[0] = Two(p[0], RdG(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.Conversion:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                o[0] = Two(p[0], CvB(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.MutualRecursionWriterLast:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                o[0] = Two(p[0], Rb(p, 1));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.MutualRecursionWriterFirst:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                p[1] = Rc(p + 2, 0);
                o[0] = Two(p[0], Rd(p, 1));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.ExtensionPinnableReference:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                o[0] = Two(p[0], FixW(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RefPropertyInValue:
            {
                Su s = default;
                s.F = 0;
                o[0] = 0;
                o[1] = 0;
                o[s.F] = s.R = 1;
                break;
            }

            case (int)CalleeWriteOrderForm.RefPropertyAssignment:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                Wv w = default;
                w.P = p;
                o[0] = Two(p[0], WrV(w));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RefPropertyAsRefArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                Wv w = default;
                w.P = p;
                o[0] = Two(p[0], WrA(w));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RefPropertyIncrement:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                Wv w = default;
                w.P = p;
                o[0] = Two(p[0], WrI(w));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.OperatorFalse:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                    p[i] = 0;
                p[6] = 2;
                Tm* w = stackalloc Tm[4];
                for (int i = 0; i < 4; i++)
                {
                    w[i] = default;
                }

                Tm a = default;
                a.V = 4;
                a.P = p;
                Tm b = a;
                w[p[6]] = a && b;
                o[0] = w[2].V;
                o[1] = w[3].V;
                break;
            }

            case (int)CalleeWriteOrderForm.ConversionOfInArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                Cv c = default;
                c.P = p;
                o[0] = Two(p[0], TIn(c));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.GetterArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = 0;
                }

                p[0] = x;
                Sh s = default;
                s.P = p;
                o[0] = Two(p[0], s.G);
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.UsingStatement:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnBUsing(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.UsingDeclaration:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnBUsingDecl(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.Lambda:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnBLambda(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.LocalFunctionRefArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnBLocFn(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.LibraryOutArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnBDivRem(p, p[1] + 198, p[2] + 98));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RightOperand:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnBBinary(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RightOperandOfAnd:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnBAnd(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RefPropertyCompound:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnRefMemberCmp(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RefPropertyParenthesized:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnRefMemberPar(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.RefPropertyInTuple:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnRefMemberTup(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.OperatorTrue:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnImplicitTrue(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.Setter:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnImplicitSet(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.OperatorTrueArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                Tb f = default;
                f.P = p;
                o[0] = Two(p[0], f ? 1 : 2);
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.ArrowGetterArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                Sh s = default;
                s.P = p;
                Sh* q = &s;
                o[0] = Two(p[0], q->G);
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.TupleConversion:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = Two(p[0], FnOperatorTup(p));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.ConversionOfConstant:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                o[0] = TwoI(p[0], 1);
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.TupleCastInIndex:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                Cv c = default;
                c.P = p;
                (Cv, int) t = (c, 1);
                o[0] = TwoR(ref p[(((int, int))t).Item2], TIn((((int, int))t).Item1));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.TupleCastInAssignmentIndex:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                Cv c = default;
                c.P = p;
                (Cv, int) t = (c, 1);
                p[(((int, int))t).Item2] = p[0];
                o[0] = p[1];
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.TupleCastInArgument:
            {
                int* p = stackalloc int[8];
                for (int i = 0; i < 8; i++)
                {
                    p[i] = i;
                }

                p[0] = x;
                Cv c = default;
                c.P = p;
                (Cv, int) t = (c, 1);
                o[0] = Two(p[0], TIn((((int, int))t).Item2));
                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.PinningExtensionBesidePrivateMethod:
            {
                int* p = stackalloc int[8];
                p[0] = x;
                p[1] = x + 1;
                p[2] = 3;
                NPinPriv s = default;
                s.P = p;
                fixed (int* q = s)
                {
                    o[0] = *q;
                }

                o[1] = p[0];
                break;
            }

            case (int)CalleeWriteOrderForm.FixedWithPinningExtensionBesidePrivateMethod:
            {
                int* p = stackalloc int[8];
                p[0] = x;
                p[1] = x + 1;
                NPinBodyPriv s = default;
                s.P = p;
                o[0] = Two(p[0], FnPinBodyPriv(s));
                o[1] = p[0];
                break;
            }
        }
    }

    [GpuKernel]
    public static void ForUnrollOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)ForUnrollOrderForm.BothByLambdaParameter:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    r = Two(c, c = 9);
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.VariableThenParameterWrite:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    r = Two(v, c = 9);
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.VariableMinusParameterWrite:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    r = v - (c = 9);
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.VariableIndexParameterWrite:
            {
                int v = 0;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    o[v] = c = 1;
                });
                break;
            }

            case (int)ForUnrollOrderForm.ParameterThenVariableWrite:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    r = Two(c, v = 9);
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.ParameterMinusVariableWrite:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    r = c - (v = 9);
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.ParameterIndexVariableWrite:
            {
                int v = 0;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    o[c] = v = 1;
                });
                break;
            }

            case (int)ForUnrollOrderForm.VariableThenRefArgument:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    r = Two(v, SetR(ref c));
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.ParameterThenVariableIncrement:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    r = Two(c, v++);
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.FieldThenParameterWrite:
            {
                Sf s = default;
                s.F = x;
                int r = 0;
                Gpu.ForUnroll(ref s.F, 0, 1, (ref int c, int k) =>
                {
                    r = Two(s.F, c = 9);
                });
                o[0] = r;
                o[1] = s.F;
                break;
            }

            case (int)ForUnrollOrderForm.NestedMacroWrite:
            {
                int v = x;
                int r = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    Gpu.ForUnroll(ref c, 0, 1, (ref int d, int j) =>
                    {
                        r = Two(v, d = 9);
                    });
                });
                o[0] = r;
                o[1] = v;
                break;
            }

            case (int)ForUnrollOrderForm.AddressFromTheParameter:
            {
                int v = x;
                int* q = null;
                Gpu.ForUnroll(ref v, 0, 1, (ref int c, int k) =>
                {
                    q = AddrP(ref c);
                });
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }
        }
    }
}
