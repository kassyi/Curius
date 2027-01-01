#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public enum ArgumentOrderHandOffForm
{
    RebindingReturned,
    RebindingOfRebinding,
    RebindingAsArgument,
    RebindingAsInitializer,
    RebindingInConditional,
    RebindingInLoop,
    RebindingReadOnly,
    RebindingPinned,
    RebindingAsReceiver,
    RebindingStoredThroughPointer,
    RebindingWritten,
    RebindingAsStatement,
    ExtensionPointer,
    ExtensionPointerThroughHelper,
    ExtensionInteger,
    ExtensionStoredThroughPointer,
    ExtensionReference,
    ExtensionByType,
    ExtensionThatWrites,
    MacroParameterWritten,
    MacroParameterPassed,
    MacroParameterIncremented,
    MacroParameterInOperator,
    MacroInsideMacro,
    MacroParameterRead
}

public partial struct HandOffTag
{
    public int F;
}

public partial struct HandOffHolder
{
    public int F;

    [GpuDeviceFunction]
    public unsafe int* AddressOfField()
    {
        fixed (int* q = &F)
        {
            return q;
        }
    }
}

public static unsafe partial class HandOffExtensions
{
    extension(HandOffTag)
    {
        [GpuDeviceFunction]
        public static int* AddressOf(ref int v)
        {
            fixed (int* q = &v)
            {
                return q;
            }
        }

        [GpuDeviceFunction]
        public static long AddressAsInteger(ref int v)
        {
            fixed (int* q = &v)
            {
                return (long)q;
            }
        }

        [GpuDeviceFunction]
        public static void Store(ref int v, int** into)
        {
            fixed (int* q = &v)
            {
                *into = q;
            }
        }

        [GpuDeviceFunction]
        public static ref int Second(ref int first, ref int second) => ref second;

        [GpuDeviceFunction]
        public static int Set(ref int v)
        {
            v = 9;
            return 1;
        }
    }
}

/// <summary>
/// Operands of which one writes a variable, and the other reads it by a reference that went through a function: as the
/// value of a ref assignment, or through a static member of an extension block. In the macro forms the reference is the
/// ref parameter of the lambda, and a later argument suspends.
/// </summary>
public static unsafe partial class ArgumentOrderHandOffKernels
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;

    [GpuDeviceFunction]
    static int Three(int a, int b, int c) => a * 1000 + b + c;

    [GpuDeviceFunction]
    static int Stop()
    {
        Gpu.SyncThreads();
        return 0;
    }

    [GpuDeviceFunction]
    static int SetTo(ref int v)
    {
        v = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static ref int Same(ref int v) => ref v;

    [GpuDeviceFunction]
    static ref int Rebound(ref int v, ref int w)
    {
        ref int r = ref w;
        return ref (r = ref v);
    }

    [GpuDeviceFunction]
    static ref int ReboundTwice(ref int v, ref int w)
    {
        ref int r = ref w;
        ref int s = ref w;
        return ref (s = ref (r = ref v));
    }

    [GpuDeviceFunction]
    static ref int ReboundArgument(ref int v, ref int w)
    {
        ref int r = ref w;
        return ref Same(ref (r = ref v));
    }

    [GpuDeviceFunction]
    static ref int ReboundInitializer(ref int v, ref int w)
    {
        ref int r = ref w;
        ref int s = ref (r = ref v);
        return ref s;
    }

    [GpuDeviceFunction]
    static ref int ReboundConditional(ref int v, ref int w)
    {
        ref int r = ref w;
        return ref (w == 1 ? ref (r = ref v) : ref w);
    }

    [GpuDeviceFunction]
    static ref int ReboundInLoop(ref int v, ref int w)
    {
        ref int r = ref w;
        for (int i = 0; i < 2; i++)
        {
            ref int s = ref (r = ref v);
            if (i == 1)
            {
                return ref s;
            }
        }

        return ref w;
    }

    [GpuDeviceFunction]
    static ref readonly int ReboundReadOnly(ref int v, ref int w)
    {
        ref readonly int r = ref w;
        return ref (r = ref v);
    }

    [GpuDeviceFunction]
    static int* ReboundPinned(ref int v, ref int w)
    {
        ref int r = ref w;
        fixed (int* q = &(r = ref v))
        {
            return q;
        }
    }

    [GpuDeviceFunction]
    static int* ReboundReceiver(ref HandOffHolder v, ref HandOffHolder w)
    {
        ref HandOffHolder r = ref w;
        return (r = ref v).AddressOfField();
    }

    [GpuDeviceFunction]
    static void ReboundStored(ref int v, ref int w, int** into)
    {
        ref int r = ref w;
        fixed (int* q = &(r = ref v))
        {
            *into = q;
        }
    }

    [GpuDeviceFunction]
    static int ReboundWritten(ref int v, ref int w)
    {
        ref int r = ref w;
        (r = ref v) = 9;
        return 1;
    }

    [GpuDeviceFunction]
    static ref int ReboundStatement(ref int v, ref int w)
    {
        ref int r = ref w;
        r = ref v;
        return ref r;
    }

    [GpuDeviceFunction]
    static int* AddressByExtension(ref int v) => HandOffExtensions.AddressOf(ref v);

    [GpuKernel]
    public static void HandOffKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)ArgumentOrderHandOffForm.RebindingReturned:
            {
                int v = x;
                int w = 1;
                ref int r = ref Rebound(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingOfRebinding:
            {
                int v = x;
                int w = 1;
                ref int r = ref ReboundTwice(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingAsArgument:
            {
                int v = x;
                int w = 1;
                ref int r = ref ReboundArgument(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingAsInitializer:
            {
                int v = x;
                int w = 1;
                ref int r = ref ReboundInitializer(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingInConditional:
            {
                int v = x;
                int w = 1;
                ref int r = ref ReboundConditional(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingInLoop:
            {
                int v = x;
                int w = 1;
                ref int r = ref ReboundInLoop(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingReadOnly:
            {
                int v = x;
                int w = 1;
                ref readonly int r = ref ReboundReadOnly(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingPinned:
            {
                int v = x;
                int w = 1;
                int* q = ReboundPinned(ref v, ref w);
                o[0] = Two(*q, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingAsReceiver:
            {
                HandOffHolder v = default;
                v.F = x;
                HandOffHolder w = default;
                int* q = ReboundReceiver(ref v, ref w);
                o[0] = Two(*q, v.F = 9);
                o[1] = v.F;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingStoredThroughPointer:
            {
                int v = x;
                int w = 1;
                int* q = null;
                ReboundStored(ref v, ref w, &q);
                o[0] = Two(*q, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingWritten:
            {
                int v = x;
                int w = 1;
                o[0] = Two(v, ReboundWritten(ref v, ref w));
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.RebindingAsStatement:
            {
                int v = x;
                int w = 1;
                ref int r = ref ReboundStatement(ref v, ref w);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.ExtensionPointer:
            {
                int v = x;
                int w = 1;
                int* q = HandOffExtensions.AddressOf(ref v);
                o[0] = Two(*q, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.ExtensionPointerThroughHelper:
            {
                int v = x;
                int w = 1;
                int* q = AddressByExtension(ref v);
                o[0] = Two(*q, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.ExtensionInteger:
            {
                int v = x;
                int w = 1;
                int* q = (int*)HandOffExtensions.AddressAsInteger(ref v);
                o[0] = Two(*q, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.ExtensionStoredThroughPointer:
            {
                int v = x;
                int w = 1;
                int* q = null;
                HandOffExtensions.Store(ref v, &q);
                o[0] = Two(*q, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.ExtensionReference:
            {
                int v = x;
                int w = 1;
                ref int r = ref HandOffExtensions.Second(ref w, ref v);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.ExtensionByType:
            {
                int v = x;
                int w = 1;
                int* q = HandOffTag.AddressOf(ref v);
                o[0] = Two(*q, v = 9);
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.ExtensionThatWrites:
            {
                int v = x;
                int w = 1;
                o[0] = Two(v, HandOffExtensions.Set(ref v));
                o[1] = v;
                break;
            }
        }
    }

    [GpuKernel]
    public static void HandOffMacroKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)ArgumentOrderHandOffForm.MacroParameterWritten:
            {
                int v = x;
                int w = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int p, int i) =>
                {
                    w = Three(v, p = 9, Stop());
                });
                o[0] = w;
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.MacroParameterPassed:
            {
                int v = x;
                int w = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int p, int i) =>
                {
                    w = Three(v, SetTo(ref p), Stop());
                });
                o[0] = w;
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.MacroParameterIncremented:
            {
                int v = x;
                int w = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int p, int i) =>
                {
                    w = Three(v, p++, Stop());
                });
                o[0] = w;
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.MacroParameterInOperator:
            {
                int v = x;
                int w = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int p, int i) =>
                {
                    w = v * 1000 + Three(0, p = 9, Stop());
                });
                o[0] = w;
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.MacroInsideMacro:
            {
                int v = x;
                int w = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int p, int i) =>
                {
                    Gpu.ForUnroll(ref p, 0, 1, (ref int q, int j) =>
                    {
                        w = Three(v, q = 9, Stop());
                    });
                });
                o[0] = w;
                o[1] = v;
                break;
            }

            case (int)ArgumentOrderHandOffForm.MacroParameterRead:
            {
                int v = x;
                int w = 0;
                Gpu.ForUnroll(ref v, 0, 1, (ref int p, int i) =>
                {
                    w = Three(p, v = 9, Stop());
                });
                o[0] = w;
                o[1] = v;
                break;
            }
        }
    }
}
