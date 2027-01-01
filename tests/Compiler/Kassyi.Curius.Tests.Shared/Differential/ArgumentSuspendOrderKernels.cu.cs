#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;
public enum SuspendedOperandForm
{
    WritingConversionParenthesizedOperand,
    WritingConversionOperand,
    WritingConversionTupleItem,
    WritingConversionOperandInArgument,
    WritingConversionBareOperandInArgument,
    WritingConversionParenthesizedArgument,
    WritingConversionArgument,
    WritingConversionNestedCast,
    WritingConversionNegated,
    WritingConversionPlusOne,
    WritingConversionProduct,
    WritingConversionConditional,
    ReadingConversionParenthesizedOperand,
    ReadingConversionOperand,
    ReadingConversionTupleItem,
    ReadingConversionOperandInArgument,
    ReadingConversionBareOperandInArgument,
    ReadingConversionParenthesizedArgument,
    ReadingConversionArgument,
    ReadingConversionNestedCast,
    ReadingConversionNegated,
    ReadingConversionPlusOne,
    ReadingConversionBesideARead,
    ReadingConversionProduct,
    ReadingConversionConditional,
    ValueConversionParenthesizedOperand,
    ValueConversionOperand,
    ValueConversionTupleItem,
    ValueConversionOperandInArgument,
    ValueConversionBareOperandInArgument,
    ValueConversionParenthesizedArgument,
    ValueConversionArgument,
    ValueConversionNestedCast,
    ValueConversionNegated,
    ValueConversionPlusOne,
    ValueConversionBesideARead,
    ValueConversionProduct,
    ValueConversionConditional
}

public enum SuspendedVariableForm
{
    PointerBeforeTheBarrier,
    PointerAfterTheBarrier,
    AddressFromACall,
    AddressInALongBeforeASuspendingArgument,
    AddressInTwoIntsBeforeASuspendingArgument,
    RefArgument,
    Assignment,
    Increment,
    MutatingReceiver,
    RefLocal,
    IndexOfItsOwnWrite,
    BetweenTwoBarriers,
    UnalignedReceiverThatReadsVolatile
}

public enum SuspendedConversionForm
{
    TupleConversionAfterSuspension,
    TupleConversionBeforeARead,
    RefStructConversionAfterSuspension,
    RefStructConversionBeforeARead,
    TupleConversionAsLaterArgument,
    RefStructConversionAsLaterArgument,
    RefStructConversionBeforeSuspension
}

public static unsafe partial class ArgumentSuspendOrderKernels
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;
    [GpuDeviceFunction]
    static int Stop()
    {
        Gpu.SyncThreads();
        return 0;
    }

    [GpuDeviceFunction]
    static int Three(int z, int a, int b) => z + a * 1000 + b;
    public unsafe partial struct S
    {
        public int* P;
        [GpuDeviceFunction]
        public static implicit operator int (S s)
        {
            *s.P = 99;
            return 1;
        }
    }

    public unsafe partial struct R
    {
        public int* P;
        [GpuDeviceFunction]
        public static implicit operator int (R s) => *s.P;
    }

    public partial struct V
    {
        public int F;
        [GpuDeviceFunction]
        public static implicit operator int (V s) => s.F;
    }

    [GpuDeviceFunction]
    static long LkAddr(ref int p)
    {
        fixed (int* q = &p)
            return (long)q;
    }

    [GpuDeviceFunction]
    static int AddressLow(ref int p)
    {
        fixed (int* q = &p)
            return (int)(long)q;
    }

    [GpuDeviceFunction]
    static int AddressHigh(ref int p)
    {
        fixed (int* q = &p)
            return (int)((long)q >> 32);
    }

    [GpuDeviceFunction]
    static int StopThenWrite(int* p, int n, int v)
    {
        Gpu.SyncThreads();
        *p = n;
        return v;
    }

    [GpuDeviceFunction]
    static int SetR(ref int p)
    {
        p = 9;
        return 1;
    }

    public partial struct Sv
    {
        public int F;
        [GpuDeviceFunction]
        public int Bump()
        {
            F = 9;
            return 1;
        }
    }

    public unsafe partial struct Hw
    {
        public int* P;
    }

    public unsafe partial struct Cv
    {
        public int V;
        [GpuDeviceFunction]
        public static implicit operator Cv(Hw h)
        {
            *h.P = 99;
            return new Cv
            {
                V = 1
            };
        }
    }

    public unsafe ref partial struct Rs
    {
        public int V;
        [GpuDeviceFunction]
        public static implicit operator Rs(Hw h)
        {
            *h.P = 99;
            return new Rs
            {
                V = 1
            };
        }
    }

    [GpuDeviceFunction]
    static int TakeT((Cv, int) a) => a.Item1.V + a.Item2;
    [GpuDeviceFunction]
    static int TakeRs(Rs a) => a.V;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]
    public unsafe partial struct UrVolRefO
    {
        public byte B;
        public UrVolRefS In;
    }

    public unsafe partial struct UrVolRefS
    {
        public int F;
        [GpuDeviceFunction]
        public int M(int* q)
        {
            UrVolRefV v = default;
            v.X = 1;
            return F + v.X + q[0];
        }
    }

    public partial struct UrVolRefV
    {
        public volatile int X;
    }

    [GpuDeviceFunction]
    static int UrVolRefUs(ref UrVolRefO w, int* q) => w.In.M(q);
    [GpuKernel]
    public static void SuspendedOperandKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)SuspendedOperandForm.WritingConversionParenthesizedOperand:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = (s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionOperand:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = s + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionTupleItem:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = (s, 2).Item1 + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionOperandInArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = Two(x, (s) + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionBareOperandInArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = Two(x, s + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionParenthesizedArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = Two((s), Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = Two(s, Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionNestedCast:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = (int)((long)(int)s + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionNegated:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = -(s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionPlusOne:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = (s) + 1 + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionProduct:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = (s) * (s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.WritingConversionConditional:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                S s = default;
                s.P = p;
                o[0] = (x > 0 ? s : s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionParenthesizedOperand:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = (s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionOperand:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = s + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionTupleItem:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = (s, 2).Item1 + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionOperandInArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = Two(x, (s) + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionBareOperandInArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = Two(x, s + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionParenthesizedArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = Two((s), Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = Two(s, Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionNestedCast:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = (int)((long)(int)s + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionNegated:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = -(s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionPlusOne:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = (s) + 1 + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionBesideARead:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = Two(p[0], (s) + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionProduct:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = (s) * (s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ReadingConversionConditional:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                R s = default;
                s.P = p;
                o[0] = (x > 0 ? s : s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionParenthesizedOperand:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = (s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionOperand:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = s + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionTupleItem:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = (s, 2).Item1 + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionOperandInArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = Two(x, (s) + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionBareOperandInArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = Two(x, s + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionParenthesizedArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = Two((s), Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = Two(s, Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionNestedCast:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = (int)((long)(int)s + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionNegated:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = -(s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionPlusOne:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = (s) + 1 + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionBesideARead:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = Two(p[0], (s) + Stop());
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionProduct:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = (s) * (s) + Stop();
                o[1] = p[0];
                break;
            }

            case (int)SuspendedOperandForm.ValueConversionConditional:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                V s = default;
                s.F = x;
                o[0] = (x > 0 ? s : s) + Stop();
                o[1] = p[0];
                break;
            }
        }
    }

    [GpuKernel]
    public static void SuspendedVariableKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)SuspendedVariableForm.PointerBeforeTheBarrier:
            {
                int v = x;
                int* q = &v;
                Stop();
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.PointerAfterTheBarrier:
            {
                int v = x;
                Stop();
                int* q = &v;
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.AddressFromACall:
            {
                int v = x;
                Stop();
                int* q = (int*)LkAddr(ref v);
                o[0] = Two(v, *q = 9);
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.AddressInALongBeforeASuspendingArgument:
            {
                int v = x;
                long l = LkAddr(ref v);
                int* q = (int*)l;
                o[0] = Two(v, StopThenWrite(q, 9, 4));
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.AddressInTwoIntsBeforeASuspendingArgument:
            {
                int v = x;
                int low = AddressLow(ref v);
                int high = AddressHigh(ref v);
                int* q = (int*)(((long)high << 32) | (uint)low);
                o[0] = Two(v, StopThenWrite(q, 9, 4));
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.RefArgument:
            {
                int v = x;
                Stop();
                o[0] = Two(v, SetR(ref v));
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.Assignment:
            {
                int v = x;
                Stop();
                o[0] = Two(v, v = 9);
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.Increment:
            {
                int v = x;
                Stop();
                o[0] = Two(v, v++);
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.MutatingReceiver:
            {
                Sv s = default;
                s.F = x;
                Stop();
                o[0] = Two(s.F, s.Bump());
                o[1] = s.F;
                break;
            }

            case (int)SuspendedVariableForm.RefLocal:
            {
                int v = x;
                Stop();
                ref int r = ref v;
                o[0] = Two(v, r = 9);
                o[1] = v;
                break;
            }

            case (int)SuspendedVariableForm.IndexOfItsOwnWrite:
            {
                int v = 0;
                Stop();
                int* q = &v;
                o[v] = *q = 1;
                break;
            }

            case (int)SuspendedVariableForm.BetweenTwoBarriers:
            {
                int v = x;
                Stop();
                o[0] = v - (v = 9);
                o[1] = v;
                Stop();
                break;
            }

            case (int)SuspendedVariableForm.UnalignedReceiverThatReadsVolatile:
            {
                int u = 3;
                int k = 0;
                int g = 0;
                int* r;
                fixed (int* r0 = o)
                {
                    r = r0;
                }

                r[0] = x * 256;
                r[1] = 0;
                Gpu.SyncThreads();
                UrVolRefO* w = (UrVolRefO*)(r + (x - 5));
                k = UrVolRefUs(ref *w, &u);
                g = r[0];
                o[0] = k;
                o[1] = g;
                break;
            }
        }
    }

    [GpuKernel]
    public static void SuspendedConversionKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)SuspendedConversionForm.TupleConversionAfterSuspension:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                Hw h = default;
                h.P = p;
                (Hw, int) t = (h, 1);
                o[0] = Two(p[0], Stop() + TakeT(((Cv, int))t));
                o[1] = p[0];
                break;
            }

            case (int)SuspendedConversionForm.TupleConversionBeforeARead:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                Hw h = default;
                h.P = p;
                (Hw, int) t = (h, 1);
                o[0] = Two(Stop() + TakeT(((Cv, int))t), p[0]);
                o[1] = p[0];
                break;
            }

            case (int)SuspendedConversionForm.RefStructConversionAfterSuspension:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                Hw h = default;
                h.P = p;
                o[0] = Two(p[0], Stop() + TakeRs(h));
                o[1] = p[0];
                break;
            }

            case (int)SuspendedConversionForm.RefStructConversionBeforeARead:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                Hw h = default;
                h.P = p;
                o[0] = Two(Stop() + TakeRs(h), p[0]);
                o[1] = p[0];
                break;
            }

            case (int)SuspendedConversionForm.TupleConversionAsLaterArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                Hw h = default;
                h.P = p;
                (Hw, int) t = (h, 1);
                o[0] = Three(Stop(), p[0], TakeT(((Cv, int))t));
                o[1] = p[0];
                break;
            }

            case (int)SuspendedConversionForm.RefStructConversionAsLaterArgument:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                Hw h = default;
                h.P = p;
                o[0] = Three(Stop(), p[0], TakeRs(h));
                o[1] = p[0];
                break;
            }

            case (int)SuspendedConversionForm.RefStructConversionBeforeSuspension:
            {
                int* p;
                fixed (int* p0 = o)
                {
                    p = p0 + 2;
                }

                p[0] = x;
                p[1] = x + 1;
                Hw h = default;
                h.P = p;
                o[0] = Three(TakeRs(h), p[0], Stop());
                o[1] = p[0];
                break;
            }
        }
    }
}
