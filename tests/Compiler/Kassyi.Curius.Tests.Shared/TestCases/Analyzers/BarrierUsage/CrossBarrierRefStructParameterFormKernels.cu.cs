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

    [GpuDeviceFunction]
    public static int StepRefLocal(CellCursor cursor)
    {
        ref int position = ref cursor.Position;
        position++;
        Gpu.SyncThreads();
        return cursor.Position;
    }

    [GpuDeviceFunction]
    public static int StepElementRefLocal(CellCursor cursor)
    {
        ref int cell = ref cursor.Cells[0];
        cell++;
        Gpu.SyncThreads();
        return cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int StepReboundRefLocal(CellCursor cursor)
    {
        ref int cell = ref cursor.Cells[0];
        ref int other = ref cell;
        other++;
        Gpu.SyncThreads();
        return cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int StepSpanLocal(CellCursor cursor)
    {
        Span<int> cells = cursor.Cells;
        cells[0]++;
        Gpu.SyncThreads();
        return cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int StepSliceOfASpanLocal(CellCursor cursor)
    {
        Span<int> cells = cursor.Cells;
        Span<int> rest = cells.Slice(1);
        rest[0]++;
        Gpu.SyncThreads();
        return cursor.Cells[1];
    }

    [GpuDeviceFunction]
    public static int FillSpan(CellCursor cursor)
    {
        ((Span<int>)cursor.Cells).Fill(1);
        Gpu.SyncThreads();
        return cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int StepLoopVariable(CellCursor cursor)
    {
        foreach (ref int cell in cursor.Cells)
        {
            cell++;
        }
        Gpu.SyncThreads();
        return cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int StepRefArgument(CellCursor cursor)
    {
        Step(ref cursor.Position);
        Gpu.SyncThreads();
        return cursor.Position;
    }

    [GpuDeviceFunction]
    public static int StepRefLocalArgument(CellCursor cursor)
    {
        ref int position = ref cursor.Position;
        Step(ref position);
        Gpu.SyncThreads();
        return cursor.Position;
    }

    [GpuDeviceFunction]
    public static int StepRefLocalInALoop(CellCursor cursor)
    {
        ref int cell = ref cursor.Cells[0];
        for (int i = 0; i < 2; i++)
        {
            ref int other = ref cell;
            other += i;
        }
        Gpu.SyncThreads();
        return cursor.Cells[0];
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

    [GpuDeviceFunction]
    public static int ReadRefLocal(CellCursor cursor)
    {
        ref int position = ref cursor.Position;
        int first = position;
        Gpu.SyncThreads();
        return first + cursor.Position;
    }

    [GpuDeviceFunction]
    public static int ReadElementRefLocal(CellCursor cursor)
    {
        ref int cell = ref cursor.Cells[0];
        int first = cell;
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadReboundRefLocal(CellCursor cursor)
    {
        ref int cell = ref cursor.Cells[0];
        ref int other = ref cell;
        int first = other;
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadSpanLocal(CellCursor cursor)
    {
        Span<int> cells = cursor.Cells;
        int first = cells[0];
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadSliceOfASpanLocal(CellCursor cursor)
    {
        Span<int> cells = cursor.Cells;
        Span<int> rest = cells.Slice(1);
        int first = rest[0];
        Gpu.SyncThreads();
        return first + cursor.Cells[1];
    }

    [GpuDeviceFunction]
    public static int ReadLoopVariable(CellCursor cursor)
    {
        int first = 0;
        foreach (ref int cell in cursor.Cells)
        {
            first += cell;
        }
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadSpanArgument(CellCursor cursor)
    {
        int first = First(cursor.Cells);
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadSpanLocalArgument(CellCursor cursor)
    {
        Span<int> cells = cursor.Cells;
        int first = First(cells);
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadElementArgument(CellCursor cursor)
    {
        int first = Peek(ref cursor.Cells[0]);
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadLocalsThatReferToEachOther(CellCursor cursor)
    {
        ref int cell = ref cursor.Cells[0];
        ref int other = ref cell;
        cell = ref other;
        int first = cell;
        Gpu.SyncThreads();
        return first + cursor.Cells[0];
    }

    // --- The callees ---

    [GpuDeviceFunction]
    public static void Step(ref int value) => value++;

    [GpuDeviceFunction]
    public static int Peek(ref int value) => value;

    [GpuDeviceFunction]
    public static int First(Span<int> values) => values[0];
}
