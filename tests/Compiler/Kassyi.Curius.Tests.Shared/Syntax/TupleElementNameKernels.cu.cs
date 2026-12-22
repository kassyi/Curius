// ReSharper disable All
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>A value whose operator macro makes the managed path copy the bodies that use it.</summary>
public partial struct TupleNameValue
{
    public int V;

    [GpuOperatorMacro(typeof(TupleNameValue), nameof(Add))]
    public static TupleNameValue operator +(TupleNameValue left, TupleNameValue right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref TupleNameValue result, TupleNameValue left, TupleNameValue right) =>
        result.V = left.V + right.V;
}

/// <summary>Device functions that read tuple elements by the names that C# infers from fields and constants.</summary>
public partial struct TupleNamePoint
{
    private const int Seven = 7;
    private int _x;
    private int _y;

    [GpuDeviceFunction]
    private static int Twice(int value)
    {
        TupleNameValue a = default;
        a.V = value;
        TupleNameValue c = default;
        c = a + a;
        return c.V;
    }

    // t._x, t._y and t.Seven are the names of the elements as they are written
    [GpuDeviceFunction]
    public int ReadInferred(int x)
    {
        _x = x;
        _y = 4;
        var t = (_x, this._y, Seven);
        TupleNameValue a = default;
        a.V = t._x * 100 + t._y * 10 + t.Seven;
        TupleNameValue c = default;
        c = a + a;
        return c.V;
    }

    [GpuDeviceFunction]
    public int ReadNested(int x)
    {
        _x = x;
        _y = 4;
        var t = ((_x, _y), _x);
        return Twice(t.Item1._y * 10 + t._x);
    }

    // The names of the target win, both fields of one name have none, and a deconstruction, a comparison and a tuple
    // assignment read no name
    [GpuDeviceFunction]
    public int ReadOther(int x)
    {
        _x = x;
        _y = 4;
        (int First, int Second) t = (_x, _y);
        var d = (_x, this._x);
        (_x, _y) = (_y, _x);
        int same = (_x, _y) == (4, x) ? 1 : 2;
        return Twice(t.First * 1000 + t.Second * 100 + d.Item2 * 10 + same);
    }
}

/// <summary>
/// Tuple elements whose names C# infers. <see cref="TupleElementNameTests"/> checks the values on the native target,
/// <c>TupleElementNameManagedTests</c> on the managed path.
/// </summary>
public static partial class TupleElementNameKernels
{
    [GpuKernel]
    public static void InferredNameKernel(int[] result)
    {
        TupleNamePoint p = default;
        result[0] = p.ReadInferred(3);
        result[1] = p.ReadNested(3);
        result[2] = p.ReadOther(3);
    }
}
