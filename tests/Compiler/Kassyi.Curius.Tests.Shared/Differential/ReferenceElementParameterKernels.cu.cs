using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A value beside a reference.</summary>
public struct KeyedData
{
    public int Key;
    public int[] Data;
}

/// <summary>Elements that contain a reference.</summary>
[InlineArray(3)]
public struct KeyedDataArray
{
    private KeyedData _element;
}

/// <summary>An inline array whose elements contain a reference, beside a span and values.</summary>
public ref struct KeyedCursor
{
    public Span<int> Data;
    public KeyedDataArray Items;
    public KeptInts Cells;

    /// <summary>The data of all threads: every key is 5, and the last two items refer to the data.</summary>
    public static implicit operator KeyedCursor(int[] data)
    {
        KeyedCursor cursor = default;
        cursor.Data = data;
        cursor.Items[0].Key = 5;
        cursor.Items[1].Key = 5;
        cursor.Items[2].Key = 5;
        cursor.Items[1].Data = data;
        cursor.Items[2].Data = data;
        cursor.Cells[0] = 1;
        return cursor;
    }
}

/// <summary>
/// By-value parameters with an inline array whose elements contain a reference. The path of a kept part has no index, so
/// every resume passes the whole array again. The data of thread t is t * 10.
/// </summary>
public static partial class ReferenceElementParameterKernels
{
    public const int ReadFormCount = 4;

    // Nothing changes an element, so this kernel stays on the state machine
    [GpuKernel]
    public static void ReadElementsKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t * ReadFormCount] = ReadKey(data);
        o[t * ReadFormCount + 1] = ReadData(data, t);
        o[t * ReadFormCount + 2] = ChangedCellBesideTheArray(data, t);
        o[t * ReadFormCount + 3] = ReadTwice(data, 0, t % 3);
    }

    // 5, 5
    [GpuDeviceFunction]
    private static int ReadKey(KeyedCursor c)
    {
        int before = c.Items[1].Key;
        Gpu.SyncThreads();
        return before * 10 + c.Items[1].Key;
    }

    [GpuDeviceFunction]
    private static int ReadData(KeyedCursor c, int t)
    {
        Gpu.SyncThreads();
        return c.Items[2].Data[t] + c.Data[t];
    }

    // The value beside the array is kept: 9 * 100 + 5 + t * 10
    [GpuDeviceFunction]
    private static int ChangedCellBesideTheArray(KeyedCursor c, int t)
    {
        c.Cells[0] = 9;
        Gpu.SyncThreads();
        return c.Cells[0] * 100 + c.Items[1].Key + c.Items[1].Data[t];
    }

    [GpuDeviceFunction]
    internal static int ReadTwice(KeyedCursor x, int later, int i)
    {
        int before = x.Items[i].Key;
        Gpu.SyncThreads();
        return before * 10 + x.Items[i].Key;
    }
}
