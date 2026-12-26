// ReSharper disable All
#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>A value whose operator macros write the result before they read the right operand again.</summary>
public struct WrappedValue
{
    public int V;

    public WrappedValue(int v) => V = v;

    [GpuOperatorMacro(typeof(OperatorMacroWrappedOperandKernels), nameof(OperatorMacroWrappedOperandKernels.And))]
    public static WrappedValue operator &(WrappedValue left, WrappedValue right) => throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(OperatorMacroWrappedOperandKernels), nameof(OperatorMacroWrappedOperandKernels.Add))]
    public static WrappedValue operator +(WrappedValue left, WrappedValue right) => throw new GpuOnlyException();

    public static bool operator true(WrappedValue value) => value.V > 0;

    public static bool operator false(WrappedValue value) => value.V < 0;
}

/// <summary><see cref="WrappedValue"/> with a target that takes its operands as <c>ref readonly</c>.</summary>
public struct WrappedReadOnlyValue
{
    public int V;

    public WrappedReadOnlyValue(int v) => V = v;

    [GpuOperatorMacro(typeof(OperatorMacroWrappedOperandKernels), nameof(OperatorMacroWrappedOperandKernels.AndReadOnly))]
    public static WrappedReadOnlyValue operator &(WrappedReadOnlyValue left, WrappedReadOnlyValue right) =>
        throw new GpuOnlyException();

    public static bool operator true(WrappedReadOnlyValue value) => value.V > 0;

    public static bool operator false(WrappedReadOnlyValue value) => value.V < 0;
}

public struct WrappedHolder
{
    public WrappedValue F;
}

/// <summary>
/// An operand of an operator macro inside parentheses, <c>x!</c>, <c>checked(x)</c> or <c>unchecked(x)</c>, which is
/// the variable x in C#: the target gets the variable itself, which is also its result here, and not a copy. A cast is
/// a value. <see cref="OperatorMacroWrappedOperandTests"/> checks the values.
/// </summary>
public static partial class OperatorMacroWrappedOperandKernels
{
    public const int AndCount = 15;
    public const int AddCount = 4;

    [GpuDeviceFunction]
    public static void And(ref WrappedValue result, in WrappedValue left, in WrappedValue right)
    {
        result.V = left.V + right.V * 10;
        result.V = result.V + right.V * 100;
    }

    [GpuDeviceFunction]
    public static void AndReadOnly(ref WrappedReadOnlyValue result, ref readonly WrappedReadOnlyValue left,
        ref readonly WrappedReadOnlyValue right)
    {
        result.V = left.V + right.V * 10;
        result.V = result.V + right.V * 100;
    }

    [GpuDeviceFunction]
    public static void Add(ref WrappedValue result, in WrappedValue left, in WrappedValue right)
    {
        result.V = left.V + right.V;
        result.V = result.V + left.V * 100;
    }

    // The right operand of && is the element that receives the result; k is 0
    [GpuKernel]
    public static void RightOperandKernel(WrappedValue[] a, WrappedHolder[] b, WrappedReadOnlyValue[] c, int[] o, int k)
    {
        WrappedValue one = new WrappedValue(1);
        WrappedValue two = new WrappedValue(2);

        a[0] = two;
        a[0] = one && a[k];
        o[0] = a[0].V;

        a[0] = two;
        a[0] = one && (a[k]);
        o[1] = a[0].V;

        a[0] = two;
        a[0] = one && a[k]!;
        o[2] = a[0].V;

        a[0] = two;
        a[0] = one && (a[k]!);
        o[3] = a[0].V;

        a[0] = two;
        a[0] = one && checked(a[k]);
        o[4] = a[0].V;

        a[0] = two;
        a[0] = one && unchecked(a[k]);
        o[5] = a[0].V;

        a[0] = two;
        a[0] = one && (checked((a[k])!));
        o[6] = a[0].V;

        // A cast is a value: the target gets a copy
        a[0] = two;
        a[0] = one && (WrappedValue)a[k];
        o[7] = a[0].V;

        b[0].F = two;
        b[0].F = one && (b[k].F);
        o[8] = b[0].F.V;

        b[0].F = two;
        b[0].F = one && (b[k]).F;
        o[9] = b[0].F.V;

        b[0].F = two;
        b[0].F = one && checked(b[k].F);
        o[10] = b[0].F.V;

        Span<WrappedValue> s = a;
        s[0] = two;
        s[0] = one && (s[k]);
        o[11] = s[0].V;

        s[0] = two;
        s[0] = one && checked(s[k]);
        o[12] = s[0].V;

        WrappedHolder local = default;
        local.F = two;
        local.F = one && checked(local.F);
        o[13] = local.F.V;

        c[0] = new WrappedReadOnlyValue(2);
        c[0] = new WrappedReadOnlyValue(1) && checked(c[k]);
        o[14] = c[0].V;
    }

    // The left operand of + is the element that receives the result; k is 0
    [GpuKernel]
    public static void LeftOperandKernel(WrappedValue[] a, int[] o, int k)
    {
        WrappedValue ten = new WrappedValue(10);

        a[0] = new WrappedValue(2);
        a[0] = a[k] + ten;
        o[0] = a[0].V;

        a[0] = new WrappedValue(2);
        a[0] = (a[k]) + ten;
        o[1] = a[0].V;

        a[0] = new WrappedValue(2);
        a[0] = a[k]! + ten;
        o[2] = a[0].V;

        a[0] = new WrappedValue(2);
        a[0] = checked(a[k]) + ten;
        o[3] = a[0].V;
    }

    // checked(x) sets the overflow context of the index inside it: with k = 1, k + int.MaxValue overflows and throws
    // before the element is read, on every path. o[0] is written only when nothing throws
    [GpuKernel]
    public static void CheckedIndexRightKernel(WrappedValue[] a, int[] o, int k)
    {
        a[0] = new WrappedValue(1) && checked(a[(k + int.MaxValue) & 0]);
        o[0] = a[0].V;
    }

    [GpuKernel]
    public static void CheckedIndexLeftKernel(WrappedValue[] a, int[] o, int k)
    {
        a[0] = checked(a[(k + int.MaxValue) & 0]) + new WrappedValue(10);
        o[0] = a[0].V;
    }

    [GpuKernel]
    public static void CheckedIndexFieldKernel(WrappedHolder[] b, int[] o, int k)
    {
        b[0].F = new WrappedValue(1) && checked(b[(k + int.MaxValue) & 0].F);
        o[0] = b[0].F.V;
    }

    // The element that receives the result, with the overflowing index inside checked(...)
    [GpuKernel]
    public static void CheckedIndexTargetKernel(WrappedValue[] a, int[] o, int k)
    {
        checked(a[(k + int.MaxValue) & 0]) = new WrappedValue(1) && new WrappedValue(2);
        o[0] = a[0].V;
    }
}
