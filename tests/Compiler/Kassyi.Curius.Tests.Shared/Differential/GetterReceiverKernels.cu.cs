#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;
public enum GetterReceiverForm
{
    PlainRead,
    ThrowAndRead,
    RefArgument,
    ThrowAndRefArgument,
    ThrowAndInArgument,
    ThrowAndFixed,
    ThrowAndRefLocal,
    ThrowAndMethod,
    ThrowAndWritingMethod,
    ThrowAndThisByRef,
    ThrowAndThisByIn,
    LambdaAndRefArgument,
    LambdaAndRead,
    InReceiver,
    TemporaryReceiver,
    ReadonlyFieldReceiver,
    VolatileRead,
    VolatileInReceiver,
    VolatileReadTwice,
    VolatileInNestedGetter,
    VolatileInReadonlyMethod,
    VolatileInReadonlyField,
    VolatileThroughPointer,
    VolatileThroughRefReadonly,
    NestedMethod,
    NestedGetter,
    NestedWritingMethod,
    NestedMethodWithoutThrow,
    IndexerRead,
    IndexerThrowAndRefArgument,
    IndexerRefArgument,
    RecursiveGetters,
    RecursiveGetterWithRefArgument
}

public static unsafe partial class GetterReceiverKernels
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;
    [GpuDeviceFunction]
    static int Len(Span<int> s) => s.Length;
    [GpuDeviceFunction]
    static int Se(int[] o)
    {
        o[1] = 7;
        return 1;
    }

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

    public unsafe partial struct GcCtlPlainS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    public unsafe partial struct GcCtlThrowS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return F + 1;
            }
        }
    }

    public unsafe partial struct GcCtlRefNoneS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                return GcCtlRefNoneRd(ref F);
            }
        }
    }

    [GpuDeviceFunction]
    static int GcCtlRefNoneRd(ref int a) => a;
    public unsafe partial struct GcThrArgRefS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return GcThrArgRefRd(ref F);
            }
        }
    }

    [GpuDeviceFunction]
    static int GcThrArgRefRd(ref int a) => a;
    public unsafe partial struct GcThrArgInS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return GcThrArgInRi(in F);
            }
        }
    }

    [GpuDeviceFunction]
    static int GcThrArgInRi(in int a) => a;
    public unsafe partial struct GcThrFixedS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                fixed (int* q = &F)
                {
                    return *q;
                }
            }
        }
    }

    public unsafe partial struct GcThrLocalRefS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                ref int r = ref F;
                return r;
            }
        }
    }

    public unsafe partial struct GcThrCallNoneS
    {
        public int F;
        public int H;
        [GpuDeviceFunction]
        public int M() => F;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return M() + 1;
            }
        }
    }

    public unsafe partial struct GcThrCallWritesS
    {
        public int F;
        public int H;
        [GpuDeviceFunction]
        public int M(ref int a)
        {
            a = 7;
            return F;
        }

        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return M(ref H) + H;
            }
        }
    }

    public unsafe partial struct GcThrSelfRefS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return GcThrSelfRefPk(ref this);
            }
        }
    }

    [GpuDeviceFunction]
    static int GcThrSelfRefPk(ref GcThrSelfRefS a)
    {
        return a.F;
    }

    public unsafe partial struct GcThrSelfInS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return GcThrSelfInPk(in this);
            }
        }
    }

    [GpuDeviceFunction]
    static int GcThrSelfInPk(in GcThrSelfInS a)
    {
        return a.F;
    }

    public unsafe partial struct GcLambdaRefS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                Func<int, int> f = a => a + 1;
                return f(GcLambdaRefRd(ref F));
            }
        }
    }

    [GpuDeviceFunction]
    static int GcLambdaRefRd(ref int a) => a;
    public unsafe partial struct GcLambdaPlainS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                Func<int, int> f = a => a + 1;
                return f(F);
            }
        }
    }

    public unsafe partial struct GcThrRecvInS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return F + 1;
            }
        }
    }

    [GpuDeviceFunction]
    static int GcThrRecvInUs(in GcThrRecvInS s) => s.G;
    public unsafe partial struct GcThrRecvValS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return F + 1;
            }
        }
    }

    [GpuDeviceFunction]
    static GcThrRecvValS GcThrRecvValMk(int v)
    {
        GcThrRecvValS c = default;
        c.F = v;
        return c;
    }

    public unsafe partial struct GcThrRecvRoS
    {
        public int F;
        public int H;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return F + 1;
            }
        }
    }

    public partial struct GcThrRecvRoW
    {
        public readonly GcThrRecvRoS C;
        public GcThrRecvRoW(GcThrRecvRoS c)
        {
            C = c;
        }

        [GpuDeviceFunction]
        public int Get() => C.G;
    }

    public unsafe partial struct GvVolPlainS
    {
        public volatile int F;
        public int H;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    public unsafe partial struct GvVolInS
    {
        public volatile int F;
        public int H;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    [GpuDeviceFunction]
    static int GvVolInUs(in GvVolInS s) => s.G;
    public unsafe partial struct GvVolValS
    {
        public volatile int F;
        public int H;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    [GpuDeviceFunction]
    static int GvVolValUs(GvVolValS s) => s.G + s.G;
    public unsafe partial struct GvVolNestedS
    {
        public volatile int F;
        public int H;
        public int G2
        {
            get
            {
                return G + 1;
            }
        }

        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    public unsafe partial struct GvVolRoMethS
    {
        public volatile int F;
        public int H;
        [GpuDeviceFunction]
        public readonly int R() => G + 1;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    public unsafe partial struct GvVolRoFieldS
    {
        public volatile int F;
        public int H;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    public partial struct GvVolRoFieldW
    {
        public readonly GvVolRoFieldS C;
        public GvVolRoFieldW(GvVolRoFieldS c)
        {
            C = c;
        }

        [GpuDeviceFunction]
        public int Get() => C.G;
    }

    public unsafe partial struct GvVolPtrS
    {
        public volatile int F;
        public int H;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    public unsafe partial struct GvVolRefLocalS
    {
        public volatile int F;
        public int H;
        public int G
        {
            get
            {
                return F + 1;
            }
        }
    }

    public partial struct GnThrMethI
    {
        public int A;
        [GpuDeviceFunction]
        public int M() => A;
        public int Q
        {
            get
            {
                return A;
            }
        }

        [GpuDeviceFunction]
        public int W()
        {
            A = A + 1;
            return A;
        }
    }

    public unsafe partial struct GnThrMethS
    {
        public int F;
        public int H;
        public GnThrMethI N;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return N.M() + 1;
            }
        }
    }

    public partial struct GnThrPropI
    {
        public int A;
        [GpuDeviceFunction]
        public int M() => A;
        public int Q
        {
            get
            {
                return A;
            }
        }

        [GpuDeviceFunction]
        public int W()
        {
            A = A + 1;
            return A;
        }
    }

    public unsafe partial struct GnThrPropS
    {
        public int F;
        public int H;
        public GnThrPropI N;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return N.Q + 1;
            }
        }
    }

    public partial struct GnThrWrI
    {
        public int A;
        [GpuDeviceFunction]
        public int M() => A;
        public int Q
        {
            get
            {
                return A;
            }
        }

        [GpuDeviceFunction]
        public int W()
        {
            A = A + 1;
            return A;
        }
    }

    public unsafe partial struct GnThrWrS
    {
        public int F;
        public int H;
        public GnThrWrI N;
        public int G
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return N.W();
            }
        }
    }

    public partial struct GnCtlMethI
    {
        public int A;
        [GpuDeviceFunction]
        public int M() => A;
        public int Q
        {
            get
            {
                return A;
            }
        }

        [GpuDeviceFunction]
        public int W()
        {
            A = A + 1;
            return A;
        }
    }

    public unsafe partial struct GnCtlMethS
    {
        public int F;
        public int H;
        public GnCtlMethI N;
        public int G
        {
            get
            {
                return N.M() + 1;
            }
        }
    }

    public unsafe partial struct GiCtlS
    {
        public int F;
        public int H;
        public int this[int i]
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return F + i;
            }
        }
    }

    public unsafe partial struct GiRefS
    {
        public int F;
        public int H;
        public int this[int i]
        {
            get
            {
                if (F < 0)
                {
                    throw new InvalidOperationException();
                }

                return GiRefRd(ref F) + i;
            }
        }
    }

    [GpuDeviceFunction]
    static int GiRefRd(ref int a) => a;
    public unsafe partial struct GiPlainRefS
    {
        public int F;
        public int H;
        public int this[int i]
        {
            get
            {
                return GiPlainRefRd(ref F) + i;
            }
        }
    }

    [GpuDeviceFunction]
    static int GiPlainRefRd(ref int a) => a;
    [GpuKernel]
    public static void GetterReceiverKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)GetterReceiverForm.PlainRead:
            {
                GcCtlPlainS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndRead:
            {
                GcCtlThrowS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.RefArgument:
            {
                GcCtlRefNoneS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndRefArgument:
            {
                GcThrArgRefS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndInArgument:
            {
                GcThrArgInS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndFixed:
            {
                GcThrFixedS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndRefLocal:
            {
                GcThrLocalRefS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndMethod:
            {
                GcThrCallNoneS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndWritingMethod:
            {
                GcThrCallWritesS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.H;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndThisByRef:
            {
                GcThrSelfRefS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ThrowAndThisByIn:
            {
                GcThrSelfInS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.LambdaAndRefArgument:
            {
                GcLambdaRefS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.LambdaAndRead:
            {
                GcLambdaPlainS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.InReceiver:
            {
                GcThrRecvInS s = default;
                s.F = x;
                o[0] = GcThrRecvInUs(in s);
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.TemporaryReceiver:
            {
                GcThrRecvValS s = default;
                s.F = x;
                o[0] = GcThrRecvValMk(x).G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.ReadonlyFieldReceiver:
            {
                GcThrRecvRoS s = default;
                s.F = x;
                GcThrRecvRoW w = new GcThrRecvRoW(s);
                o[0] = w.Get();
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.VolatileRead:
            {
                GvVolPlainS s = default;
                s.F = x;
                o[0] = s.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.VolatileInReceiver:
            {
                GvVolInS s = default;
                s.F = x;
                o[0] = GvVolInUs(in s);
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.VolatileReadTwice:
            {
                GvVolValS s = default;
                s.F = x;
                o[0] = GvVolValUs(s);
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.VolatileInNestedGetter:
            {
                GvVolNestedS s = default;
                s.F = x;
                o[0] = s.G2;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.VolatileInReadonlyMethod:
            {
                GvVolRoMethS s = default;
                s.F = x;
                o[0] = s.R();
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.VolatileInReadonlyField:
            {
                GvVolRoFieldS s = default;
                s.F = x;
                GvVolRoFieldW w = new GvVolRoFieldW(s);
                o[0] = w.Get();
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.VolatileThroughPointer:
            {
                GvVolPtrS s = default;
                s.F = x;
                GvVolPtrS* a = &s;
                o[0] = a->G;
                o[1] = a->F;
                break;
            }

            case (int)GetterReceiverForm.VolatileThroughRefReadonly:
            {
                GvVolRefLocalS s = default;
                s.F = x;
                ref readonly GvVolRefLocalS r = ref s;
                o[0] = r.G;
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.NestedMethod:
            {
                GnThrMethS s = default;
                s.F = x;
                s.N.A = x;
                o[0] = s.G;
                o[1] = s.N.A;
                break;
            }

            case (int)GetterReceiverForm.NestedGetter:
            {
                GnThrPropS s = default;
                s.F = x;
                s.N.A = x;
                o[0] = s.G;
                o[1] = s.N.A;
                break;
            }

            case (int)GetterReceiverForm.NestedWritingMethod:
            {
                GnThrWrS s = default;
                s.F = x;
                s.N.A = x;
                o[0] = s.G;
                o[1] = s.N.A;
                break;
            }

            case (int)GetterReceiverForm.NestedMethodWithoutThrow:
            {
                GnCtlMethS s = default;
                s.F = x;
                s.N.A = x;
                o[0] = s.G;
                o[1] = s.N.A;
                break;
            }

            case (int)GetterReceiverForm.IndexerRead:
            {
                GiCtlS s = default;
                s.F = x;
                o[0] = s[1];
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.IndexerThrowAndRefArgument:
            {
                GiRefS s = default;
                s.F = x;
                o[0] = s[1];
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.IndexerRefArgument:
            {
                GiPlainRefS s = default;
                s.F = x;
                o[0] = s[1];
                o[1] = s.F;
                break;
            }

            case (int)GetterReceiverForm.RecursiveGetters:
            {
                Rg g = default;
                g.F = x;
                o[0] = Two(g.P, g.F = 9);
                o[1] = g.A * 10 + g.B;
                break;
            }

            case (int)GetterReceiverForm.RecursiveGetterWithRefArgument:
            {
                Rr g = default;
                g.F = x;
                o[0] = Two(g.Q, g.F = 8);
                o[1] = g.P;
                break;
            }
        }
    }
}
