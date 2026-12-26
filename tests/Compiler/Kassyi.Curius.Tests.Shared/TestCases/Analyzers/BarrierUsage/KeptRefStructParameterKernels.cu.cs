using System;
using Kassyi.Curius.Core;
using static Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage.SpanCursorFunctions;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

/// <summary>A span beside a value.</summary>
public ref partial struct SpanCursor
{
    public Span<int> Data;
    public int Position;

    [GpuDeviceFunction]
    public void Move(int by) => Position += by;

    [GpuDeviceFunction]
    public void Consume() => Data = Data.Slice(1);

    [GpuDeviceFunction]
    public void MoveAndConsume()
    {
        Move(1);
        Consume();
    }
}

public ref struct NestedSpanCursor
{
    public SpanCursor Inner;
    public int Tag;
}

public ref struct ValueCursor
{
    public int Position;
}

public ref struct AnchoredCursor
{
    public ref int Anchor;
    public int Position;
}

[SkipSnapshotConsistency("Analyzer-only case")]
public static partial class SpanCursorFunctions
{
    [GpuDeviceFunction]
    public static void MoveByReference(ref SpanCursor cursor) => cursor.Move(1);

    [GpuDeviceFunction]
    public static void ConsumeByReference(ref SpanCursor cursor) => cursor.Data = cursor.Data.Slice(1);

    [GpuDeviceFunction]
    public static void ConsumeSpan(ref Span<int> span) => span = span.Slice(1);

    // Changes the span only of its own copy
    [GpuDeviceFunction]
    public static int ConsumeCopy(SpanCursor cursor)
    {
        cursor.Consume();
        return cursor.Data[0];
    }
}

/// <summary>Every function is reported at its parameter c: the change is lost when the CPU paths resume.</summary>
[SkipSnapshotConsistency("Analyzer-only case")]
public static partial class LostParameterKernels
{
    [GpuDeviceFunction]
    public static int SpanAssigned(SpanCursor c)
    {
        c.Data = c.Data.Slice(1);
        Gpu.SyncThreads();
        return c.Data[0];
    }

    // The value is kept only together with the whole parameter
    [GpuDeviceFunction]
    public static int SpanAndValueAssigned(SpanCursor c)
    {
        c.Position++;
        c.Data = c.Data.Slice(1);
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    public static int SpanAssignedInAMethod(SpanCursor c)
    {
        c.Consume();
        Gpu.SyncThreads();
        return c.Data[0];
    }

    [GpuDeviceFunction]
    public static int SpanAssignedInAMethodOfAMethod(SpanCursor c)
    {
        c.MoveAndConsume();
        Gpu.SyncThreads();
        return c.Data[0];
    }

    [GpuDeviceFunction]
    public static int SpanAssignedByReference(SpanCursor c)
    {
        ConsumeByReference(ref c);
        Gpu.SyncThreads();
        return c.Data[0];
    }

    [GpuDeviceFunction]
    public static int SpanFieldPassedByReference(SpanCursor c)
    {
        ConsumeSpan(ref c.Data);
        Gpu.SyncThreads();
        return c.Data[0];
    }

    [GpuDeviceFunction]
    public static int NestedSpanAssigned(NestedSpanCursor c)
    {
        c.Inner.Data = c.Inner.Data.Slice(1);
        Gpu.SyncThreads();
        return c.Inner.Data[0];
    }

    [GpuDeviceFunction]
    public static int WholeValueAssigned(SpanCursor c, SpanCursor other)
    {
        c = other;
        Gpu.SyncThreads();
        return c.Data[0];
    }

    [GpuDeviceFunction]
    public static int SpanAssignedThroughARefLocal(SpanCursor c)
    {
        ref SpanCursor alias = ref c;
        alias.Data = alias.Data.Slice(1);
        Gpu.SyncThreads();
        return c.Data[0];
    }

    // The ref field, which the frame of the managed path cannot hold, comes again from the argument with every resume
    [GpuDeviceFunction]
    public static int RefFieldReassigned(AnchoredCursor c, int[] cells)
    {
        c.Anchor = ref cells[0];
        Gpu.SyncThreads();
        return c.Anchor;
    }

    // The parameters of a kernel come from the launch, not from a function that calls it
    [GpuKernel]
    public static void KernelParameter(SpanCursor c, int[] o)
    {
        c.Position++;
        Gpu.SyncThreads();
        o[ThreadIndex.X] = c.Position;
    }

    [GpuKernel]
    public static void KernelParameterWithoutASpan(ValueCursor c, int[] o)
    {
        c.Position++;
        Gpu.SyncThreads();
        o[ThreadIndex.X] = c.Position;
    }
}

/// <summary>No function is reported: the CPU paths keep the values, and the span comes with every resume.</summary>
[SkipSnapshotConsistency("Analyzer-only case")]
public static partial class KeptParameterFunctions
{
    [GpuDeviceFunction]
    public static int ValueAssigned(SpanCursor c)
    {
        c.Position++;
        c.Data[0] = 1;
        Gpu.SyncThreads();
        return c.Position + c.Data[0];
    }

    [GpuDeviceFunction]
    public static int ValueAssignedInAMethod(SpanCursor c)
    {
        c.Move(1);
        Gpu.SyncThreads();
        return c.Position + c.Data[0];
    }

    [GpuDeviceFunction]
    public static int ValueAssignedByReference(SpanCursor c)
    {
        MoveByReference(ref c);
        Gpu.SyncThreads();
        return c.Position + c.Data[0];
    }

    [GpuDeviceFunction]
    public static int NestedValueAssigned(NestedSpanCursor c)
    {
        c.Tag = 1;
        c.Inner.Move(1);
        Gpu.SyncThreads();
        return c.Tag + c.Inner.Position + c.Inner.Data[0];
    }

    // The ref field comes again from the argument, which nothing changes, and the frame keeps the value beside it
    [GpuDeviceFunction]
    public static int ValueBesideARefField(AnchoredCursor c)
    {
        c.Position++;
        Gpu.SyncThreads();
        return c.Position + c.Anchor;
    }

    [GpuDeviceFunction]
    public static int SpanAssignedInACopy(SpanCursor c)
    {
        c.Position++;
        int head = ConsumeCopy(c);
        Gpu.SyncThreads();
        return c.Position + c.Data[0] + head;
    }
}
