using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

[InlineArray(2)]
public struct CursorCells
{
    private int _element;
}

/// <summary>A ref struct with parts that are changed through a reference to them.</summary>
public unsafe ref struct CellCursor
{
    public CursorCells Cells;
    public fixed int Buffer[2];
    public int Position;
    public int Other;
}

[SkipSnapshotConsistency("Analyzer-only case")]
public static unsafe partial class CrossBarrierRefStructParameterFormKernels
{
    // --- Reported (CURI0039): a part of the parameter is changed before the split point and read after it ---

    [GpuDeviceFunction]
    public static int StepInlineArrayElement(CellCursor cursor)
    {
        cursor.Cells[0]++;
        Gpu.SyncThreads();
        return cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int StepElementOfASpan(CellCursor cursor)
    {
        ((Span<int>)cursor.Cells)[0]++;
        Gpu.SyncThreads();
        return cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int StepFixedBufferElement(CellCursor cursor)
    {
        cursor.Buffer[0]++;
        Gpu.SyncThreads();
        return cursor.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int StepRefConditional(CellCursor cursor, bool c)
    {
        (c ? ref cursor.Position : ref cursor.Other)++;
        Gpu.SyncThreads();
        return cursor.Position;
    }

    // --- Not reported: the parameter is only read near the same forms ---

    [GpuDeviceFunction]
    public static int ReadInlineArrayElement(CellCursor cursor)
    {
        int first = cursor.Cells[0];
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadElementOfASpan(CellCursor cursor)
    {
        int first = ((Span<int>)cursor.Cells)[0];
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadFixedBufferElement(CellCursor cursor)
    {
        int first = cursor.Buffer[cursor.Position];
        Gpu.SyncThreads();
        return first + cursor.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int ReadRefConditional(CellCursor cursor, bool c)
    {
        int first = (c ? ref cursor.Position : ref cursor.Other);
        Gpu.SyncThreads();
        return first + cursor.Position;
    }
}
