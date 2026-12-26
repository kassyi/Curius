#nullable enable
#pragma warning disable CS8656
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A non-readonly struct whose method and getter change <see cref="X"/> (the receiver is the variable itself).</summary>
public partial struct IterVarCounter
{
    public int X;

    public IterVarCounter(int x)
    {
        X = x;
    }

    [GpuDeviceFunction]
    public int AddGet(int v)
    {
        X += v;
        return X;
    }

    public int Next => AddGet(1);

    public int this[int v] => AddGet(v);
}

/// <summary>A struct whose getter returns a reference to the next element of an array.</summary>
public struct IterVarCursor
{
    public int[] Data;
    public int At;

    public ref int Next => ref Data[At++];
}

/// <summary>A struct whose field has a ref-returning getter that changes it.</summary>
public struct IterVarCursorHolder
{
    public IterVarCursor Cursor;
}

/// <summary>A disposable struct resource for <see langword="using"/> variables.</summary>
public partial struct IterVarResource : IDisposable
{
    public int X;

    public IterVarResource(int x)
    {
        X = x;
    }

    [GpuDeviceFunction]
    public int AddGet(int v)
    {
        X += v;
        return X;
    }

    public void Dispose()
    {
    }
}

/// <summary>A struct whose field has a mutating method: the field of a readonly variable is called on a copy.</summary>
public struct IterVarOuter
{
    public IterVarCounter Inner;
}

/// <summary>A disposable struct that holds a struct with a mutating method.</summary>
public partial struct IterVarOuterResource : IDisposable
{
    public IterVarCounter Inner;

    public void Dispose()
    {
    }
}

/// <summary>
/// Kernels that call a mutating struct method or getter on a <see langword="foreach"/>, <see langword="using"/> or
/// pattern variable. C# passes the variable itself as the receiver (no defensive copy); only <see langword="in"/>,
/// <see langword="ref readonly"/> and <see langword="readonly"/> variables are copied. Every kernel writes
/// <c>r[2 * t]</c> and <c>r[2 * t + 1]</c>.
/// </summary>
[SkipSnapshotConsistency("Value tests only: the receiver rule is checked by running the kernels, not by a snapshot")]
public static partial class IterationVariableReceiverKernels
{
    [GpuKernel]
    public static void ForeachMethodKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void ForeachGetterKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.Next;
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    // The barrier makes the CPU paths lower the foreach to an indexed loop with an ordinary local.
    [GpuKernel]
    public static void ForeachAcrossBarrierKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.AddGet(5);
            Gpu.SyncThreads();
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void UsingVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        using var d = new IterVarResource(3);
        int ret = d.AddGet(5);
        r[t * 2] = d.X;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void UsingStatementKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int ret;
        int x;
        using (var d = new IterVarResource(3))
        {
            ret = d.AddGet(5);
            x = d.X;
        }
        r[t * 2] = x;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void PatternVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var source = new IterVarCounter(3);
        int ret = 0;
        int x = 0;
        if (source is IterVarCounter p)
        {
            ret = p.AddGet(5);
            x = p.X;
        }
        r[t * 2] = x;
        r[t * 2 + 1] = ret;
    }

    // A foreach variable over a span is a copy of the element: the call changes the copy, not the span.
    [GpuKernel]
    public static void ForeachSpanVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var seg = items.AsSpan(t * 3, 3);
        int sum = 0;
        foreach (var c in seg)
        {
            c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = seg[0].X;
    }

    [GpuKernel]
    public static void ForeachRefVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var seg = items.AsSpan(t * 3, 3);
        int sum = 0;
        foreach (ref var c in seg)
        {
            c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = seg[0].X;
    }

    // A ref readonly foreach variable is a readonly variable: C# calls the method on a copy.
    [GpuKernel]
    public static void ForeachRefReadonlyVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var seg = items.AsSpan(t * 3, 3);
        int sum = 0;
        int ret = 0;
        foreach (ref readonly var c in seg)
        {
            ret += c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    // A field of a foreach or using variable is a value in C#: the method is called on a copy of the field.
    [GpuKernel]
    public static void ForeachFieldMethodKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.Inner.AddGet(5);
            sum += c.Inner.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void ForeachFieldGetterKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.Inner.Next;
            sum += c.Inner.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    // The state machines keep the variable in an ordinary local or context field, which C# would not copy.
    [GpuKernel]
    public static void ForeachFieldAcrossBarrierKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.Inner.AddGet(5);
            Gpu.SyncThreads();
            sum += c.Inner.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void UsingFieldMethodKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int ret;
        int x;
        using (var d = new IterVarOuterResource { Inner = new IterVarCounter(3) })
        {
            ret = d.Inner.AddGet(5);
            x = d.Inner.X;
        }
        r[t * 2] = x;
        r[t * 2 + 1] = ret;
    }

    // An in parameter that a frame holds across the barrier stays readonly: 8 in the return value, 3 in the variable.
    [GpuKernel]
    public static void InParameterFieldAcrossBarrierKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var source = new IterVarOuter { Inner = new IterVarCounter(3) };
        int both = AddAcrossBarrier(in source);
        r[t * 2] = both % 100;
        r[t * 2 + 1] = both / 100;
    }

    [GpuDeviceFunction]
    private static int AddAcrossBarrier(in IterVarOuter c)
    {
        int ret = (c.Inner).AddGet(5);
        Gpu.SyncThreads();
        return ret * 100 + c.Inner.X;
    }

    // checked(x) and unchecked(x) are the variable x: a readonly field behind them is still called on a copy.
    // A copy gives 8 + 4 * 10 + 8 * 100 = 848 and keeps 3 in the variable.
    [GpuKernel]
    public static void InParameterWrappedFieldAcrossBarrierKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var source = new IterVarOuter { Inner = new IterVarCounter(3) };
        int both = AddWrappedAcrossBarrier(in source);
        r[t * 2] = both % 100;
        r[t * 2 + 1] = both / 100;
    }

    [GpuDeviceFunction]
    private static int AddWrappedAcrossBarrier(in IterVarOuter c)
    {
        int ret = checked(c.Inner).AddGet(5) + unchecked(c.Inner).Next * 10 + checked(c).Inner[5] * 100;
        Gpu.SyncThreads();
        return ret * 100 + c.Inner.X;
    }

    [GpuKernel]
    public static void ForeachWrappedFieldAcrossBarrierKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += checked(c.Inner).AddGet(5) + unchecked(c.Inner).Next + checked(c).Inner[5];
            Gpu.SyncThreads();
            sum += c.Inner.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    // The result of the getter is assigned: the getter still runs on a copy, so both writes reach the same element.
    [GpuKernel]
    public static void InParameterRefGetterAcrossBarrierKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var source = new IterVarCursorHolder { Cursor = new IterVarCursor { Data = r, At = t * 2 } };
        r[t * 2] = 0;
        r[t * 2 + 1] = 0;
        int moved = WriteTwiceAcrossBarrier(in source) - t * 2;
        r[t * 2 + 1] += moved;
    }

    [GpuDeviceFunction]
    private static int WriteTwiceAcrossBarrier(in IterVarCursorHolder c)
    {
        c.Cursor.Next += 7;
        c.Cursor.Next += 7;
        Gpu.SyncThreads();
        return c.Cursor.At;
    }

    [GpuKernel]
    public static void ForeachFieldAccessorsAcrossBarrierKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += (c.Inner).Next + c.Inner[5];
            Gpu.SyncThreads();
            sum += c.Inner.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    // The opposite side: a ref foreach variable and a pattern variable are variables, and so are their fields.
    [GpuKernel]
    public static void ForeachRefFieldMethodKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var seg = items.AsSpan(t * 3, 3);
        int sum = 0;
        int ret = 0;
        foreach (ref var c in seg)
        {
            ret += c.Inner.AddGet(5);
            sum += c.Inner.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void PatternFieldMethodKernel(int[] data, IterVarOuter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var source = new IterVarOuter { Inner = new IterVarCounter(3) };
        int ret = 0;
        int x = 0;
        if (source is IterVarOuter p)
        {
            ret = p.Inner.AddGet(5);
            x = p.Inner.X;
        }
        r[t * 2] = x;
        r[t * 2 + 1] = ret;
    }
}
