#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential kernels that pass a property of an imported type (<c>Value</c> and <c>HasValue</c> of a
/// <c>Nullable&lt;T&gt;</c>, <c>Length</c> of a span) to an <c>in</c> parameter while the call writes the variable that
/// the property is read from. C# passes the value that the property had. <c>o[0]</c> is the result.
/// </summary>
public static partial class PropertyValueArgumentDifferentialKernels
{
    [GpuDeviceFunction]
    private static int ReadAfterSet(in int value, ref int? variable)
    {
        variable = 9;
        return value * 10 + variable.GetValueOrDefault();
    }

    [GpuKernel]
    public static void ValueKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = ReadAfterSet(q.Value, ref q);
    }

    [GpuKernel]
    public static void CastValueKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = ReadAfterSet((int)q.Value, ref q);
    }

    [GpuKernel]
    public static void SuppressedValueKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = ReadAfterSet(q.Value!, ref q); // the ! is the form under test; q = x, so Value is set
    }

    [GpuDeviceFunction]
    private static int Replace(ref int? variable)
    {
        variable = 9;
        return 7;
    }

    [GpuDeviceFunction]
    private static int DigitsIn(in int a, int b) => a * 10 + b;

    // The argument beside it writes q, not the callee
    [GpuKernel]
    public static void ValueBesideWriteKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = DigitsIn(q.Value, Replace(ref q));
    }

    [GpuDeviceFunction]
    private static int ReadAfterSetPair(in int value, ref PropertyValuePair? variable)
    {
        variable = new PropertyValuePair { X = 9 };
        return value * 10 + variable.GetValueOrDefault().X;
    }

    [GpuKernel]
    public static void FieldOfValueKernel(int[] o, int x)
    {
        PropertyValuePair? q = new PropertyValuePair { X = x };
        o[0] = ReadAfterSetPair(q.Value.X, ref q);
    }

    // The receiver of a readonly method is a copy of the value as well
    [GpuKernel]
    public static void ReceiverKernel(int[] o, int x)
    {
        PropertyValuePair? q = new PropertyValuePair { X = x };
        o[0] = q.Value.ReadAfterSet(ref q);
    }

    [GpuDeviceFunction]
    private static int ReadAfterClear(in bool value, ref int? variable)
    {
        variable = null;
        return (value ? 10 : 0) + (variable.HasValue ? 1 : 0);
    }

    [GpuKernel]
    public static void HasValueKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = ReadAfterClear(q.HasValue, ref q) + x;
    }

    [GpuDeviceFunction]
    private static int ReadAfterSlice(in int length, ref Span<int> span)
    {
        span = span.Slice(1);
        return length * 10 + span.Length;
    }

    [GpuKernel]
    public static void SpanLengthKernel(int[] o, int x)
    {
        Span<int> span = o;
        o[0] = ReadAfterSlice(span.Length, ref span) + x;
    }

    [GpuDeviceFunction]
    private static int ReadAfterWrite(in int value, int[] items)
    {
        items[0] = 9;
        return value * 10 + items[0];
    }

    // An element of an array is a variable, also when the array comes from a property
    [GpuKernel]
    public static void ElementOfValueKernel(int[] o, int x)
    {
        PropertyValueHolder? q = new PropertyValueHolder { Items = o };
        o[0] = x;
        o[0] = ReadAfterWrite(q.Value.Items[0], o);
    }
}

public partial struct PropertyValuePair
{
    public int X;

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public readonly int ReadAfterSet(ref PropertyValuePair? variable)
    {
        variable = new PropertyValuePair { X = 9 };
        return X * 10 + variable.GetValueOrDefault().X;
    }
}

public struct PropertyValueHolder
{
    public int[] Items;
}
