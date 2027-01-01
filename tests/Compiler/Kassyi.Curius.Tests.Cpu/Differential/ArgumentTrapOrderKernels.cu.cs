#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;
public enum TrapOrderForm
{
    DivisionThenArrayWrite,
    ArrayWriteThenDivision,
    OverflowThenDivision,
    DivisionThenOverflow,
    ArrayWritePlusDivision,
    DivisionPlusArrayWrite,
    DivisionInIndexOfWritingValue,
    NullArrayTargetOfWritingValue,
    DivisionInCompoundIndex,
    NullArrayCompoundTarget,
    NullElementByRefThenWrite,
    NullElementByRefThenDivision,
    DivisionThenNullArrayArgument,
    NullArrayArgumentThenDivision,
    NullArrayArgumentThenWrite,
    OverflowThenNullArrayArgument,
    NullArrayArgumentThenOverflow,
    NullElementThenDivision,
    DivisionThenNullElement,
    WriteThenNullElement,
    NullElementThenWrite,
    PointerWriteThenDivision,
    DivisionThenPointerWrite,
    PointerWritePlusDivision,
    DivisionPlusPointerWrite,
    DivisionInPointerIndexOfWritingValue,
    PointerWriteThenNullValue,
    NullValueThenPointerWrite,
    PointerWriteThenOverflow,
    OverflowThenPointerWrite
}

public enum CheckOrderForm
{
    DivisionPlusOverflowInIndex,
    OverflowPlusDivisionInIndex,
    DivisionInIndexOverflowInValue,
    OverflowInIndexDivisionInValue,
    DivisionInIndexCompoundOverflow,
    OverflowInIndexCompoundDivision,
    DivisionShiftedByOverflow,
    OverflowDividedByDivision,
    DivisionDividedByOverflow,
    DivisionInCalleeThenOverflowInCallee,
    OverflowInCalleeThenDivisionInCallee,
    DivisionInConditionalThenOverflow,
    DivisionInRefLocalIndex,
    LoopThenDivision,
    DivisionThenLoop,
    LoopThenWrite,
    ThrowingLoopThenWrite,
    WriteThenThrowingLoop,
    OverflowThenThrowingLoop
}

public enum LiftedTrapOrderForm
{
    DivisionAlone,
    WriteThenDivision,
    DivisionThenWrite,
    WritePlusDivision,
    DivisionPlusWrite,
    DivisionInIndexOfWritingValue,
    WriteThenRemainder,
    WriteThenCompoundDivision,
    OverflowThenDivision,
    DivisionThenOverflow,
    OverflowThenDivisionInCallee,
    WriteThenDivisionByInt,
    TupleUnwrapAlone,
    WriteThenTupleUnwrap
}

public enum UsingTrapOrderForm
{
    NoException,
    DivisionAlone,
    WriteThenDivision,
    DivisionThenWrite,
    WritePlusDivision,
    DivisionPlusWrite,
    WriteInIndexDivisionInValue,
    DivisionInIndexWriteInValue,
    WriteInIndexCompoundDivision,
    UsingStatement,
    WriteThenDivisionInCallee,
    DivisionThenWriteInCallee,
    CopiedResource,
    CopiedResourceNoException,
    WriteThenThrowingCallee,
    WriteThenOverflow,
    WriteThenNullValue,
    WritingGetterThenDivision,
    DivisionThenWritingGetter,
    RequiredParameterBesideInterface,
    PatternBesideInterface
}

public enum SkippedValueForm
{
    ThrowingFallback,
    ThrowingLambdaFallback,
    QuietFallback,
    QuietLambdaFallback,
    FallbackOfNull,
    ThrowingDivisor,
    QuietDivisor,
    LambdaDivisor,
    DivisorOfCompound
}

public static unsafe partial class ArgumentTrapOrderKernels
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
    }

    [GpuDeviceFunction]
    static int TakeS(Sv s, int b) => s.F * 1000 + b;
    [GpuDeviceFunction]
    static int TakeB(Sv s, int b) => s.B[0] * 1000 + b;
    public partial struct Pt
    {
        public int F;
        public int G;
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
    static int Len(Span<int> s) => s.Length;
    [GpuDeviceFunction]
    static int Div(int a, int b) => a / b;
    [GpuDeviceFunction]
    static int Add(int a, int b) => checked(a + b);
    [GpuDeviceFunction]
    static int Loop(int n)
    {
        while (true)
        {
            if (--n <= 0)
            {
                return 3;
            }
        }
    }

    [GpuDeviceFunction]
    static int LoopThrow(int n)
    {
        while (true)
        {
            if (--n <= 0)
            {
                return 3 / n;
            }
        }
    }

    public partial struct Rg
    {
        public int F;
        public int P { get => F > 9 ? P : F; }
        public int A { get => F > 9 ? B : F; }
        public int B { get => F > 9 ? A : F + 1; }
    }

    public partial struct Rr
    {
        public int F;
        [GpuDeviceFunction]
        static int Rd(ref int r) => r;
        public int P { get => F > 9 ? P : Rd(ref F); }
        public int Q => P + 1;
    }

    [GpuDeviceFunction]
    static int QLift(int? n, int? m) => (n / m)is null ? 1 : 2;
    public unsafe partial struct Dz : IDisposable
    {
        public int* P;
        public int F;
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
                F = 9;
                return 1;
            }
        }

        [GpuDeviceFunction]
        public void Dispose()
        {
            P[1] = F;
        }
    }

    [GpuDeviceFunction]
    static Dz Mk(int* p)
    {
        Dz d = default;
        d.P = p;
        d.F = 3;
        return d;
    }

    [GpuDeviceFunction]
    static int Thr(int z)
    {
        if (z == 0)
            throw new InvalidOperationException();
        return z;
    }

    public unsafe ref partial struct Rx : IDisposable
    {
        public int* P;
        [GpuDeviceFunction]
        public void Dispose(int a = 2)
        {
            P[1] = a;
        }

        void IDisposable.Dispose()
        {
            P[1] = 3;
        }
    }

    public unsafe ref partial struct Rq : IDisposable
    {
        public int* P;
        [GpuDeviceFunction]
        public void Dispose(int a)
        {
            P[1] = a;
        }

        void IDisposable.Dispose()
        {
            P[1] = 3;
        }
    }

    public unsafe ref partial struct Rb : IDisposable
    {
        public int* P;
        [GpuDeviceFunction]
        public void Dispose()
        {
            P[1] = 7;
        }

        void IDisposable.Dispose()
        {
            P[1] = 3;
        }
    }

    [GpuDeviceFunction]
    static int FnA(int* q, int z)
    {
        using Dz d = Mk(q);
        return Two(d.Bump(), 10 / z);
    }

    [GpuDeviceFunction]
    static int FnB(int* q, int z)
    {
        using Dz d = Mk(q);
        return Two(10 / z, d.Bump());
    }

    [GpuDeviceFunction]
    static int NvThrFb(int v)
    {
        if (v < 0)
        {
            throw new InvalidOperationException();
        }

        return v + 1;
    }

    [GpuDeviceFunction]
    static int NvOkThrFb(int v)
    {
        if (v < 0)
        {
            throw new InvalidOperationException();
        }

        return v + 1;
    }

    [GpuDeviceFunction]
    static int NvNullThrFb(int v)
    {
        if (v < 0)
        {
            throw new InvalidOperationException();
        }

        return v + 1;
    }

    [GpuDeviceFunction]
    static int DvThrFb(int v)
    {
        if (v < 0)
        {
            throw new InvalidOperationException();
        }

        return v + 1;
    }

    [GpuDeviceFunction]
    static int DvOkThrFb(int v)
    {
        if (v < 0)
        {
            throw new InvalidOperationException();
        }

        return v + 1;
    }

    [GpuDeviceFunction]
    static int DvAssignFb(int v)
    {
        if (v < 0)
        {
            throw new InvalidOperationException();
        }

        return v + 1;
    }

    [GpuKernel]
    public static void TrapOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)TrapOrderForm.DivisionThenArrayWrite:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(10 / z, Se(o));
                break;
            }

            case (int)TrapOrderForm.ArrayWriteThenDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(Se(o), 10 / z);
                break;
            }

            case (int)TrapOrderForm.OverflowThenDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(checked(x + big), 10 / z);
                break;
            }

            case (int)TrapOrderForm.DivisionThenOverflow:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(10 / z, checked(x + big));
                break;
            }

            case (int)TrapOrderForm.ArrayWritePlusDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Se(o) + 10 / z;
                break;
            }

            case (int)TrapOrderForm.DivisionPlusArrayWrite:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = 10 / z + Se(o);
                break;
            }

            case (int)TrapOrderForm.DivisionInIndexOfWritingValue:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[10 / z] = Se(o);
                break;
            }

            case (int)TrapOrderForm.NullArrayTargetOfWritingValue:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                a2[0] = Se(o);
                break;
            }

            case (int)TrapOrderForm.DivisionInCompoundIndex:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[10 / z] += Se(o);
                break;
            }

            case (int)TrapOrderForm.NullArrayCompoundTarget:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                a2[0] += Se(o);
                break;
            }

            case (int)TrapOrderForm.NullElementByRefThenWrite:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = TwoR(ref a2[0], Se(o));
                break;
            }

            case (int)TrapOrderForm.NullElementByRefThenDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = TwoR(ref a2[0], 10 / z);
                break;
            }

            case (int)TrapOrderForm.DivisionThenNullArrayArgument:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = ArrB(10 / z, a2);
                break;
            }

            case (int)TrapOrderForm.NullArrayArgumentThenDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = ArrA(a2, 10 / z);
                break;
            }

            case (int)TrapOrderForm.NullArrayArgumentThenWrite:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = ArrA(a2, Se(o));
                break;
            }

            case (int)TrapOrderForm.OverflowThenNullArrayArgument:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = ArrB(checked(x + big), a2);
                break;
            }

            case (int)TrapOrderForm.NullArrayArgumentThenOverflow:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = ArrA(a2, checked(x + big));
                break;
            }

            case (int)TrapOrderForm.NullElementThenDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(a2[0], 10 / z);
                break;
            }

            case (int)TrapOrderForm.DivisionThenNullElement:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(10 / z, a2[0]);
                break;
            }

            case (int)TrapOrderForm.WriteThenNullElement:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(Se(o), a2[0]);
                break;
            }

            case (int)TrapOrderForm.NullElementThenWrite:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int[]? a2 = null;
                if (z != 0)
                {
                    a2 = o;
                }

                o[0] = Two(a2[0], Se(o));
                break;
            }

            case (int)TrapOrderForm.PointerWriteThenDivision:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                o[0] = Two(q[1] = 7, 10 / z);
                break;
            }

            case (int)TrapOrderForm.DivisionThenPointerWrite:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                o[0] = Two(10 / z, q[1] = 7);
                break;
            }

            case (int)TrapOrderForm.PointerWritePlusDivision:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                o[0] = (q[1] = 7) + 10 / z;
                break;
            }

            case (int)TrapOrderForm.DivisionPlusPointerWrite:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                o[0] = 10 / z + (q[1] = 7);
                break;
            }

            case (int)TrapOrderForm.DivisionInPointerIndexOfWritingValue:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                q[10 / z] = (q[1] = 7);
                break;
            }

            case (int)TrapOrderForm.PointerWriteThenNullValue:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                o[0] = Two(q[1] = 7, n.Value);
                break;
            }

            case (int)TrapOrderForm.NullValueThenPointerWrite:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                o[0] = Two(n.Value, q[1] = 7);
                break;
            }

            case (int)TrapOrderForm.PointerWriteThenOverflow:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                int big = int.MaxValue;
                o[0] = Two(q[1] = 7, checked(x + big));
                break;
            }

            case (int)TrapOrderForm.OverflowThenPointerWrite:
            {
                int z = x - 5;
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                int big = int.MaxValue;
                o[0] = Two(checked(x + big), q[1] = 7);
                break;
            }
        }
    }

    [GpuKernel]
    public static void CheckOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)CheckOrderForm.DivisionPlusOverflowInIndex:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                p[(10 / z) + checked(x + big)]++;
                break;
            }

            case (int)CheckOrderForm.OverflowPlusDivisionInIndex:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                p[checked(x + big) + 10 / z]++;
                break;
            }

            case (int)CheckOrderForm.DivisionInIndexOverflowInValue:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                p[10 / z] = checked(x + big);
                break;
            }

            case (int)CheckOrderForm.OverflowInIndexDivisionInValue:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                p[checked(x + big) & 1] = 10 / z;
                break;
            }

            case (int)CheckOrderForm.DivisionInIndexCompoundOverflow:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                p[10 / z] += checked(x + big);
                break;
            }

            case (int)CheckOrderForm.OverflowInIndexCompoundDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                p[checked(x + big) & 1] /= z;
                break;
            }

            case (int)CheckOrderForm.DivisionShiftedByOverflow:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = (10 / z) << checked(x + big);
                break;
            }

            case (int)CheckOrderForm.OverflowDividedByDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = checked(x + big) / (10 / z);
                break;
            }

            case (int)CheckOrderForm.DivisionDividedByOverflow:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = (10 / z) / checked(x + big);
                break;
            }

            case (int)CheckOrderForm.DivisionInCalleeThenOverflowInCallee:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(Div(x, z), Add(x, big));
                break;
            }

            case (int)CheckOrderForm.OverflowInCalleeThenDivisionInCallee:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(Add(x, big), Div(x, z));
                break;
            }

            case (int)CheckOrderForm.DivisionInConditionalThenOverflow:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(x > 1 ? 10 / z : 0, checked(x + big));
                break;
            }

            case (int)CheckOrderForm.DivisionInRefLocalIndex:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                ref int r = ref p[10 / z];
                o[0] = Two(r, 1);
                break;
            }

            case (int)CheckOrderForm.LoopThenDivision:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(Loop(x), 10 / z);
                break;
            }

            case (int)CheckOrderForm.DivisionThenLoop:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(10 / z, Loop(x));
                break;
            }

            case (int)CheckOrderForm.LoopThenWrite:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(Loop(x), Se(o));
                break;
            }

            case (int)CheckOrderForm.ThrowingLoopThenWrite:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(LoopThrow(x), Se(o));
                break;
            }

            case (int)CheckOrderForm.WriteThenThrowingLoop:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(Se(o), LoopThrow(x));
                break;
            }

            case (int)CheckOrderForm.OverflowThenThrowingLoop:
            {
                int z = x - 5;
                int big = int.MaxValue;
                int* p = stackalloc int[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = 0;
                }

                o[0] = Two(checked(x + big), LoopThrow(x));
                break;
            }
        }
    }

    [GpuKernel]
    public static void LiftedTrapOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)LiftedTrapOrderForm.DivisionAlone:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = (n / m)is null ? 1 : 2;
                break;
            }

            case (int)LiftedTrapOrderForm.WriteThenDivision:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = Two(Se(o), (n / m)is null ? 1 : 2);
                break;
            }

            case (int)LiftedTrapOrderForm.DivisionThenWrite:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = Two((n / m)is null ? 1 : 2, Se(o));
                break;
            }

            case (int)LiftedTrapOrderForm.WritePlusDivision:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = Se(o) + ((n / m)is null ? 1 : 2);
                break;
            }

            case (int)LiftedTrapOrderForm.DivisionPlusWrite:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = ((n / m)is null ? 1 : 2) + Se(o);
                break;
            }

            case (int)LiftedTrapOrderForm.DivisionInIndexOfWritingValue:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                int* q = stackalloc int[4];
                q[(n / m)is null ? 1 : 0] = Se(o);
                break;
            }

            case (int)LiftedTrapOrderForm.WriteThenRemainder:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = Two(Se(o), (n % m)is null ? 1 : 2);
                break;
            }

            case (int)LiftedTrapOrderForm.WriteThenCompoundDivision:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = Two(Se(o), (n /= m)is null ? 1 : 2);
                break;
            }

            case (int)LiftedTrapOrderForm.OverflowThenDivision:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                int big = int.MaxValue;
                o[0] = Two(checked(x + big), (n / m)is null ? 1 : 2);
                break;
            }

            case (int)LiftedTrapOrderForm.DivisionThenOverflow:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                int big = int.MaxValue;
                o[0] = Two((n / m)is null ? 1 : 2, checked(x + big));
                break;
            }

            case (int)LiftedTrapOrderForm.OverflowThenDivisionInCallee:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                int big = int.MaxValue;
                o[0] = Two(checked(x + big), QLift(n, m));
                break;
            }

            case (int)LiftedTrapOrderForm.WriteThenDivisionByInt:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                o[0] = Two(Se(o), (n / z)is null ? 1 : 2);
                break;
            }

            case (int)LiftedTrapOrderForm.TupleUnwrapAlone:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                int? e = null;
                if (z != 0)
                {
                    e = 1;
                }

                (int? , int) tn = (e, 2);
                o[0] = (((int, int))tn).Item2;
                break;
            }

            case (int)LiftedTrapOrderForm.WriteThenTupleUnwrap:
            {
                int z = x - 5;
                int? n = x;
                int? m = z;
                int? e = null;
                if (z != 0)
                {
                    e = 1;
                }

                (int? , int) tn = (e, 2);
                o[0] = Two(Se(o), (((int, int))tn).Item2);
                break;
            }
        }
    }

    [GpuKernel]
    public static void UsingTrapOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)UsingTrapOrderForm.NoException:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = Two(d.Bump(), 10 / (z + 1));
                break;
            }

            case (int)UsingTrapOrderForm.DivisionAlone:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = 10 / z;
                break;
            }

            case (int)UsingTrapOrderForm.WriteThenDivision:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = Two(d.Bump(), 10 / z);
                break;
            }

            case (int)UsingTrapOrderForm.DivisionThenWrite:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = Two(10 / z, d.Bump());
                break;
            }

            case (int)UsingTrapOrderForm.WritePlusDivision:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = d.Bump() + 10 / z;
                break;
            }

            case (int)UsingTrapOrderForm.DivisionPlusWrite:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = 10 / z + d.Bump();
                break;
            }

            case (int)UsingTrapOrderForm.WriteInIndexDivisionInValue:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                int* w = stackalloc int[16];
                w[d.Bump()] = 10 / z;
                break;
            }

            case (int)UsingTrapOrderForm.DivisionInIndexWriteInValue:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                int* w = stackalloc int[16];
                w[10 / z] = d.Bump();
                break;
            }

            case (int)UsingTrapOrderForm.WriteInIndexCompoundDivision:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                int* w = stackalloc int[16];
                w[1] = 0;
                w[d.Bump()] += 10 / z;
                break;
            }

            case (int)UsingTrapOrderForm.UsingStatement:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using (Dz d = Mk(q))
                {
                    o[0] = Two(d.Bump(), 10 / z);
                }

                break;
            }

            case (int)UsingTrapOrderForm.WriteThenDivisionInCallee:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                o[0] = FnA(q, z);
                break;
            }

            case (int)UsingTrapOrderForm.DivisionThenWriteInCallee:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                o[0] = FnB(q, z);
                break;
            }

            case (int)UsingTrapOrderForm.CopiedResource:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                Dz s = Mk(q);
                using (s)
                {
                    o[0] = Two(s.Bump(), 10 / z);
                }

                break;
            }

            case (int)UsingTrapOrderForm.CopiedResourceNoException:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                Dz s = Mk(q);
                using (s)
                {
                    s.Bump();
                }

                break;
            }

            case (int)UsingTrapOrderForm.WriteThenThrowingCallee:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = Two(d.Bump(), Thr(z));
                break;
            }

            case (int)UsingTrapOrderForm.WriteThenOverflow:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                int big = int.MaxValue;
                o[0] = Two(d.Bump(), checked(x + big));
                break;
            }

            case (int)UsingTrapOrderForm.WriteThenNullValue:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                int? n = null;
                if (z != 0)
                {
                    n = 1;
                }

                o[0] = Two(d.Bump(), n.Value);
                break;
            }

            case (int)UsingTrapOrderForm.WritingGetterThenDivision:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = Two(d.Next, 10 / z);
                break;
            }

            case (int)UsingTrapOrderForm.DivisionThenWritingGetter:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                int z = x - 5;
                using Dz d = Mk(q);
                o[0] = Two(10 / z, d.Next);
                break;
            }

            case (int)UsingTrapOrderForm.RequiredParameterBesideInterface:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                Rq d = default;
                d.P = q;
                using (d)
                {
                    o[0] = 1;
                }

                break;
            }

            case (int)UsingTrapOrderForm.PatternBesideInterface:
            {
                int* q;
                fixed (int* r = o)
                {
                    q = r;
                }

                Rb d = default;
                d.P = q;
                using (d)
                {
                    o[0] = 1;
                }

                break;
            }
        }
    }

    [GpuKernel]
    public static void SkippedValueKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)SkippedValueForm.ThrowingFallback:
            {
                int? n = x;
                o[1] = 1;
                o[0] = n.GetValueOrDefault(NvThrFb(-x));
                break;
            }

            case (int)SkippedValueForm.ThrowingLambdaFallback:
            {
                Func<int, int> f = a =>
                {
                    if (a < 0)
                    {
                        throw new InvalidOperationException();
                    }

                    return a + 1;
                };
                int? n = x;
                o[1] = 1;
                o[0] = n.GetValueOrDefault(f(-x));
                break;
            }

            case (int)SkippedValueForm.QuietFallback:
            {
                int? n = x;
                o[1] = 1;
                o[0] = n.GetValueOrDefault(NvOkThrFb(x));
                break;
            }

            case (int)SkippedValueForm.QuietLambdaFallback:
            {
                Func<int, int> f = a => a + 1;
                int? n = x;
                o[1] = 1;
                o[0] = n.GetValueOrDefault(f(x));
                break;
            }

            case (int)SkippedValueForm.FallbackOfNull:
            {
                int? n = x > 9 ? x : (int? )null;
                o[1] = 1;
                o[0] = n.GetValueOrDefault(NvNullThrFb(x));
                break;
            }

            case (int)SkippedValueForm.ThrowingDivisor:
            {
                o[1] = 1;
                o[0] = 100 / DvThrFb(-x);
                break;
            }

            case (int)SkippedValueForm.QuietDivisor:
            {
                o[1] = 1;
                o[0] = 100 / DvOkThrFb(x);
                break;
            }

            case (int)SkippedValueForm.LambdaDivisor:
            {
                Func<int, int> f = a =>
                {
                    if (a < 0)
                    {
                        throw new InvalidOperationException();
                    }

                    return a + 1;
                };
                o[1] = 1;
                o[0] = 100 / f(x);
                break;
            }

            case (int)SkippedValueForm.DivisorOfCompound:
            {
                int y = 100;
                y /= DvAssignFb(x);
                o[1] = 1;
                o[0] = y;
                break;
            }
        }
    }
}
