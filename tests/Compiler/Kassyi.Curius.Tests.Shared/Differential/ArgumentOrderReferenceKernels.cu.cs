#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public enum ArgumentOrderReferenceForm
{
    WholeAssigned,
    WholeAssignedAfterCondition,
    WholeAssignedAfterRebinding,
    AssignmentAsArgument,
    AssignmentAsFirstArgument,
    OperatorThenCall,
    OperatorThenElement,
    ClearedByReference,
    ClearedByOut,
    DefaultAssigned,
    IndexOfTarget,
    InParameter,
    ScopedLocal,
    HolderAssigned,
    HolderAssignedAsArgument,
    FieldAssignedAsArgument,
    FieldAssigned,
    InsideDeviceFunction,
    ThroughRefLocal,
    ThroughRefConditional,
    NestedLoops,
    ElementOfLoopVariable,
    ReadByWritableLoop,
    LoopThatKeepsNothing
}

[InlineArray(4)]
public partial struct ReadOnlyOrderArray
{
    public int E;
}

[InlineArray(2)]
public partial struct ReadOnlyOrderNested
{
    public ReadOnlyOrderArray E;
}

public partial struct ReadOnlyOrderHolder
{
    public int Pad;
    public ReadOnlyOrderArray B;
}

/// <summary>
/// Operands of which one reads through a reference that a function gives back, and the other writes the whole variable.
/// The function gets the reference from <c>foreach (ref readonly ...)</c>.
/// </summary>
public static unsafe partial class ArgumentOrderReferenceKernels
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;

    [GpuDeviceFunction]
    static ref readonly int First(ref ReadOnlyOrderArray b, ref int z)
    {
        foreach (ref readonly int e in b)
        {
            return ref e;
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref readonly int FirstOfIn(in ReadOnlyOrderArray b, ref int z)
    {
        foreach (ref readonly int e in b)
        {
            return ref e;
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref int FirstWritable(ref ReadOnlyOrderArray b, ref int z)
    {
        foreach (ref int e in b)
        {
            return ref e;
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref readonly int Find(ref ReadOnlyOrderArray b, ref int z, int k)
    {
        foreach (ref readonly int e in b)
        {
            if (e == k)
            {
                return ref e;
            }
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref readonly int FirstByLocal(ref ReadOnlyOrderArray b, ref int z)
    {
        ref readonly int r = ref z;
        foreach (ref readonly int e in b)
        {
            r = ref e;
            break;
        }

        return ref r;
    }

    [GpuDeviceFunction]
    static ref readonly int FirstThroughLocal(ref ReadOnlyOrderArray b, ref int z)
    {
        ref ReadOnlyOrderArray q = ref b;
        foreach (ref readonly int e in q)
        {
            return ref e;
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref readonly int FirstOfEither(ref ReadOnlyOrderArray b, ref ReadOnlyOrderArray d, ref int z)
    {
        foreach (ref readonly int e in z == 1 ? ref b : ref d)
        {
            return ref e;
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref readonly int FirstOfHolder(ref ReadOnlyOrderHolder h, ref int z)
    {
        foreach (ref readonly int e in h.B)
        {
            return ref e;
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref readonly int FirstOfNested(ref ReadOnlyOrderNested b, ref int z)
    {
        foreach (ref readonly ReadOnlyOrderArray row in b)
        {
            foreach (ref readonly int e in row)
            {
                return ref e;
            }
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static ref readonly int FirstOfRow(ref ReadOnlyOrderNested b, ref int z)
    {
        foreach (ref readonly ReadOnlyOrderArray row in b)
        {
            return ref row[0];
        }

        return ref z;
    }

    [GpuDeviceFunction]
    static int Sum(ref ReadOnlyOrderArray b)
    {
        int sum = 0;
        foreach (ref readonly int e in b)
        {
            sum += e;
        }

        return sum;
    }

    [GpuDeviceFunction]
    static int Second(ReadOnlyOrderArray b) => b[1];

    [GpuDeviceFunction]
    static int PadOf(ReadOnlyOrderHolder h) => h.Pad;

    [GpuDeviceFunction]
    static int Clear(ref ReadOnlyOrderArray b)
    {
        b = default;
        return 1;
    }

    [GpuDeviceFunction]
    static int ClearOut(out ReadOnlyOrderArray b)
    {
        b = default;
        return 1;
    }

    [GpuDeviceFunction]
    static int Inner(int x)
    {
        ReadOnlyOrderArray b = default;
        b[0] = x;
        ReadOnlyOrderArray c = default;
        int z = 1;
        ref readonly int r = ref First(ref b, ref z);
        return Two(r, Second(b = c));
    }

    [GpuKernel]
    public static void ReferenceOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)ArgumentOrderReferenceForm.WholeAssigned:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = Two(r, (b = c)[1]);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.WholeAssignedAfterCondition:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref Find(ref b, ref z, x);
                o[0] = Two(r, (b = c)[1]);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.WholeAssignedAfterRebinding:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref FirstByLocal(ref b, ref z);
                o[0] = Two(r, (b = c)[1]);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.AssignmentAsArgument:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = Two(r, Second(b = c));
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.AssignmentAsFirstArgument:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = Two(Second(b = c), r);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.OperatorThenCall:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = r * 1000 + Second(b = c);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.OperatorThenElement:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = r * 1000 + (b = c)[1];
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.ClearedByReference:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = Two(r, Clear(ref b));
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.ClearedByOut:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = Two(r, ClearOut(out b));
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.DefaultAssigned:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                o[0] = Two(r, Second(b = default));
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.IndexOfTarget:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref First(ref b, ref z);
                int* k = stackalloc int[8];
                k[5] = 0;
                k[r] = Second(b = c) + 9;
                o[0] = k[5];
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.InParameter:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref FirstOfIn(in b, ref z);
                o[0] = Two(r, (b = c)[1]);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.ScopedLocal:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                scoped ref readonly int r = ref First(ref b, ref z);
                o[0] = Two(r, (b = c)[1]);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.HolderAssigned:
            {
                ReadOnlyOrderHolder h = default;
                h.B[0] = x;
                ReadOnlyOrderHolder g = default;
                int z = 1;
                ref readonly int r = ref FirstOfHolder(ref h, ref z);
                o[0] = Two(r, (h = g).Pad);
                o[1] = h.B[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.HolderAssignedAsArgument:
            {
                ReadOnlyOrderHolder h = default;
                h.B[0] = x;
                ReadOnlyOrderHolder g = default;
                int z = 1;
                ref readonly int r = ref FirstOfHolder(ref h, ref z);
                o[0] = Two(r, PadOf(h = g));
                o[1] = h.B[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.FieldAssignedAsArgument:
            {
                ReadOnlyOrderHolder h = default;
                h.B[0] = x;
                ReadOnlyOrderHolder g = default;
                int z = 1;
                ref readonly int r = ref FirstOfHolder(ref h, ref z);
                o[0] = Two(r, Second(h.B = g.B));
                o[1] = h.B[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.FieldAssigned:
            {
                ReadOnlyOrderHolder h = default;
                h.B[0] = x;
                ReadOnlyOrderHolder g = default;
                int z = 1;
                ref readonly int r = ref FirstOfHolder(ref h, ref z);
                o[0] = Two(r, (h.B = g.B)[1]);
                o[1] = h.B[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.InsideDeviceFunction:
            {
                o[0] = Inner(x);
                o[1] = 0;
                break;
            }

            case (int)ArgumentOrderReferenceForm.ThroughRefLocal:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref readonly int r = ref FirstThroughLocal(ref b, ref z);
                o[0] = Two(r, Second(b = c));
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.ThroughRefConditional:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ReadOnlyOrderArray d = default;
                ref readonly int r = ref FirstOfEither(ref b, ref d, ref z);
                o[0] = Two(r, Second(b = c));
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.NestedLoops:
            {
                ReadOnlyOrderNested b = default;
                b[0][0] = x;
                ReadOnlyOrderNested c = default;
                int z = 1;
                ref readonly int r = ref FirstOfNested(ref b, ref z);
                o[0] = Two(r, (b = c)[1][1]);
                o[1] = b[0][0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.ElementOfLoopVariable:
            {
                ReadOnlyOrderNested b = default;
                b[0][0] = x;
                ReadOnlyOrderNested c = default;
                int z = 1;
                ref readonly int r = ref FirstOfRow(ref b, ref z);
                o[0] = Two(r, (b = c)[1][1]);
                o[1] = b[0][0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.ReadByWritableLoop:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                ref int r = ref FirstWritable(ref b, ref z);
                o[0] = Two(r, (b = c)[1]);
                o[1] = b[0];
                break;
            }

            case (int)ArgumentOrderReferenceForm.LoopThatKeepsNothing:
            {
                ReadOnlyOrderArray b = default;
                b[0] = x;
                b[1] = 6;
                ReadOnlyOrderArray c = default;
                int z = 1;
                int t = Sum(ref b);
                o[0] = Two(t, (b = c)[1]);
                o[1] = b[0];
                break;
            }
        }
    }
}
