using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public static partial class PositionOps
{
    [GpuDeviceFunction]
    public static void Add(uint[] result, uint[] left, uint[] right)
    {
    }

    [GpuDeviceFunction]
    public static void Next(uint[] result, uint[] operand)
    {
    }
}

// The target writes the result into the buffer of the assignment target, so an inner operator has nowhere to go
public readonly ref struct BufferRef
{
    public readonly uint[] Data;

    public BufferRef(uint[] data) => Data = data;

    [GpuOperatorMacro(typeof(PositionOps), nameof(PositionOps.Add))]
    public static BufferRef operator +(BufferRef left, BufferRef right) => throw new InvalidOperationException();

    [GpuOperatorMacro(typeof(PositionOps), nameof(PositionOps.Next))]
    public static BufferRef operator ++(BufferRef operand) => throw new InvalidOperationException();

    public static implicit operator BufferRef(uint[] data) => new(data);

    public static implicit operator uint[](BufferRef value) => value.Data;
}

public static partial class OperatorMacroPositionKernels
{
    // CURI0003: a + b inside c + (...) has no storage of its own for its result
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NestedBufferKernel(uint[] left, uint[] right, uint[] output)
    {
        BufferRef a = left;
        BufferRef b = right;
        BufferRef c = output;
        c = c + (a + b);
    }

    // CURI0003: an operator macro is expanded only in an assignment statement
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void OutsideAssignmentKernel(uint[] left, uint[] right)
    {
        BufferRef a = left;
        BufferRef b = right;
        ++a;
        a++;
        BufferRef t = a + b;
    }
}

// NarrowValue converts to WideValue, but the temporary of an inner operator is passed as it is
public struct NarrowValue
{
    public int Value;

    [GpuOperatorMacro(typeof(WidthOps), nameof(WidthOps.SubNarrow))]
    public static NarrowValue operator -(NarrowValue left, NarrowValue right) => throw new InvalidOperationException();

    public static implicit operator WideValue(NarrowValue value) => new() { Value = value.Value };
}

public struct WideValue
{
    public long Value;

    [GpuOperatorMacro(typeof(WidthOps), nameof(WidthOps.SubWide))]
    public static WideValue operator -(WideValue left, WideValue right) => throw new InvalidOperationException();
}

public static partial class WidthOps
{
    [GpuDeviceFunction]
    public static void SubNarrow(ref NarrowValue result, NarrowValue left, NarrowValue right)
    {
    }

    [GpuDeviceFunction]
    public static void SubWide(ref WideValue result, WideValue left, WideValue right)
    {
    }
}

public static partial class OperatorMacroPositionKernels
{
    // CURI0003: a - b is a NarrowValue, but the operand of the outer - takes a WideValue
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConvertedNestedKernel(long[] output)
    {
        WideValue w = default;
        NarrowValue a = default;
        NarrowValue b = default;
        w = w - (a - b);
        output[0] = w.Value;
    }
}

// A cast pair with user-defined conversions around an operator macro: the expansion would drop both conversions
public struct CastValue
{
    public int Value;

    [GpuOperatorMacro(typeof(CastOps), nameof(CastOps.Sub))]
    public static CastValue operator -(CastValue left, CastValue right) => throw new InvalidOperationException();

    public static explicit operator CastProbe(CastValue value) => new() { Value = value.Value + 1000 };
}

public struct CastProbe
{
    public int Value;

    public static explicit operator CastValue(CastProbe probe) => new() { Value = probe.Value + 1 };
}

public static partial class CastOps
{
    [GpuDeviceFunction]
    public static void Sub(ref CastValue result, CastValue left, CastValue right)
    {
    }
}

public static partial class OperatorMacroPositionKernels
{
    // CURI0003: a - b is under user-defined conversions, nested and at the top level
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UserDefinedCastKernel(int[] output)
    {
        CastValue a = default;
        CastValue b = default;
        CastValue c = default;
        c = c - (CastValue)(CastProbe)(a - b);
        c = (CastValue)(CastProbe)(a - b);
        output[0] = c.Value;
    }
}

// An operator macro that returns a number: a numeric or enum cast around it converts the value
public struct ProductValue
{
    public int Value;

    [GpuOperatorMacro(typeof(ProductOps), nameof(ProductOps.Dot))]
    public static int operator *(ProductValue left, ProductValue right) => throw new InvalidOperationException();

    [GpuOperatorMacro(typeof(ProductOps), nameof(ProductOps.Scale))]
    public static int operator *(ProductValue left, int right) => throw new InvalidOperationException();
}

public enum ProductKind : byte
{
    None
}

public static partial class ProductOps
{
    [GpuDeviceFunction]
    public static void Dot(ref int result, ProductValue left, ProductValue right)
    {
    }

    [GpuDeviceFunction]
    public static void Scale(ref int result, ProductValue left, int right)
    {
    }
}

public static partial class OperatorMacroPositionKernels
{
    // CURI0003: u * v is under a conversion that changes the value, at the top level and nested; (int) is an identity
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NumericCastKernel(int[] output)
    {
        ProductValue u = default;
        ProductValue v = default;
        int d = 0;
        ProductKind kind = default;
        d = (byte)(u * v);
        d = (int)(byte)(u * v);
        d = (int)(long)(u * v);
        kind = (ProductKind)(u * v);
        d = u * (byte)(u * v);
        d = (int)(u * v);
        d = u * (int)(u * v);
        output[0] = d + (int)kind;
    }
}

// An operator macro declared to return int?: it is not lifted, so it expands, and a cast around it converts the value
public struct OptionalProductValue
{
    public int Value;

    [GpuOperatorMacro(typeof(OptionalProductOps), nameof(OptionalProductOps.Remainder))]
    public static int? operator %(OptionalProductValue left, OptionalProductValue right) =>
        throw new InvalidOperationException();

    [GpuOperatorMacro(typeof(OptionalProductOps), nameof(OptionalProductOps.Join))]
    public static int? operator ^(OptionalProductValue left, int? right) => throw new InvalidOperationException();
}

public static partial class OptionalProductOps
{
    [GpuDeviceFunction]
    public static void Remainder(ref int? result, OptionalProductValue left, OptionalProductValue right)
    {
    }

    [GpuDeviceFunction]
    public static void Join(ref int? result, OptionalProductValue left, int? right)
    {
    }
}

public static partial class OperatorMacroPositionKernels
{
    // CURI0003: u % v is under a conversion of its int? result, at the top level and nested; (int?) is an identity
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableCastKernel(int[] output)
    {
        OptionalProductValue u = default;
        OptionalProductValue v = default;
        int? k = null;
        int d = 0;
        k = (byte)(u % v);
        k = (byte?)(u % v);
        k = u ^ (byte)(u % v);
        d = (int)(u % v);
        k = (int?)(u % v);
        k = u ^ (int?)(u % v);
        output[0] = d + k.GetValueOrDefault();
    }
}
