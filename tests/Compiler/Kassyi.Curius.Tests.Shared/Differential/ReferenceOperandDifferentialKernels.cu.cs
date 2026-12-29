#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for the ways to write a variable that is passed by reference without a keyword: to the
/// <c>in</c> operand of an operator macro, to an <c>in</c> or <c>ref readonly</c> parameter, and as the receiver of a
/// getter. The callee writes the variable and reads it again, so a copy gives another value.
/// </summary>
public static unsafe partial class ReferenceOperandDifferentialKernels
{
    public const int MacroForms = 9;

    public const int ArgumentForms = 7;

    // Writes the result, then reads left again: 101 * (left + right) when they are one variable
    [GpuDeviceFunction]
    public static void AddAndReadLeft(ref OperandCell result, in OperandCell left, in OperandCell right)
    {
        result.V = left.V + right.V;
        result.V = result.V + left.V * 100;
    }

    // x + 7 when x is target, x when x is a copy
    [GpuDeviceFunction]
    public static int ReadAfterWrite(in int x, ref int target)
    {
        target = x + 7;
        return x;
    }

    [GpuDeviceFunction]
    public static int ReadOnlyAfterWrite(ref readonly int x, ref int target)
    {
        target = x + 7;
        return x;
    }

    [GpuDeviceFunction]
    public static ref int Same(ref int x) => ref x;

    // The getter adds 1 to its receiver. C# runs it on a copy of a field of an in parameter
    [GpuDeviceFunction]
    public static int ReadCounted(in OperandOuter outer) =>
        // ! states that the variable is not null; it is written here because the test is about x! being the variable x
        (outer.Inner!.Counted * 1000) + outer.Inner.X;

    [GpuKernel]
    public static void MacroOperandKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0x3FF;
        int row = tid * MacroForms;
        var ten = new OperandCell(10);
        var other = new OperandCell(-1);

        var a = new OperandCell(x);
        OperandCell* p = &a;
        a = p[0] + ten;
        r[row] = a.V;

        a = new OperandCell(x);
        a = *p + ten;
        r[row + 1] = a.V;

        var b = new OperandCell(x);
        b = (b) + ten;
        r[row + 2] = b.V;

        // ! states that the variable is not null; it is written here because the test is about x! being the variable x
        b = new OperandCell(x);
        b = b! + ten;
        r[row + 3] = b.V;

        var pair = new OperandPair { First = new OperandCell(x) };
        OperandPair* q = &pair;
        pair.First = q->First + ten;
        r[row + 4] = pair.First.V;

        b = new OperandCell(x);
        b = (x >= 0 ? ref b : ref other) + ten;
        r[row + 5] = b.V;

        OperandInline2 buf = default;
        buf[1] = new OperandCell(x);
        buf[1] = buf[1] + ten;
        r[row + 6] = buf[1].V;

        pair.First = new OperandCell(x);
        pair.AddToFirst(ten);
        r[row + 7] = pair.First.V;

        b = new OperandCell(x);
        b.AddToThis(ten);
        r[row + 8] = b.V;
    }

    [GpuKernel]
    public static void InArgumentKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0x3FF;
        int row = tid * ArgumentForms;
        int other = -1;

        int v = x;
        ref int same = ref v;
        r[row] = ReadAfterWrite((x >= 0 ? ref v : ref other), ref v);

        // ! states that the variable is not null; it is written here because the test is about x! being the variable x
        v = x;
        r[row + 1] = ReadAfterWrite(same!, ref v);

        v = x;
        r[row + 2] = ReadAfterWrite((same), ref v);

        v = x;
        int* p = &v;
        r[row + 3] = ReadAfterWrite((*p)!, ref v);

        v = x;
        r[row + 4] = ReadAfterWrite(Same(ref v)!, ref v);

        r[row + 6] = x;
        r[row + 5] = ReadAfterWrite(r[row + 6]!, ref r[row + 6]);

        v = x;
#pragma warning disable CS9192 // The argument of a ref readonly parameter is given without the keyword on purpose
        r[row + 6] = ReadOnlyAfterWrite((same), ref v);
#pragma warning restore CS9192
    }

    [GpuKernel]
    public static void SuppressedReceiverKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var outer = new OperandOuter { Inner = new OperandCounter { X = xs[tid] & 0x3FF } };
        r[tid] = ReadCounted(in outer);
    }
}

/// <summary>A value whose operator macro takes both operands by <c>in</c> and reads the left one after it writes the result.</summary>
public partial struct OperandCell
{
    public int V;

    public OperandCell(int v) => V = v;

    [GpuOperatorMacro(typeof(ReferenceOperandDifferentialKernels), nameof(ReferenceOperandDifferentialKernels.AddAndReadLeft))]
    public static OperandCell operator +(OperandCell left, OperandCell right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public void AddToThis(OperandCell right)
    {
        this = this + right;
    }
}

/// <summary>A struct whose field is the result and the left operand of an operator macro.</summary>
public partial struct OperandPair
{
    public int Pad;
    public OperandCell First;

    [GpuDeviceFunction]
    public void AddToFirst(OperandCell right)
    {
        First = First + right;
    }
}

[InlineArray(2)]
public struct OperandInline2
{
    private OperandCell _element;
}

/// <summary>A struct with a getter that changes it.</summary>
public struct OperandCounter
{
    public int X;

    public int Counted => ++X;
}

public struct OperandOuter
{
    public OperandCounter Inner;
}
