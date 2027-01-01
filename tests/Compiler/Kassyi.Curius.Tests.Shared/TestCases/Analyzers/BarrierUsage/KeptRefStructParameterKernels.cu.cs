using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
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

public partial struct KeyedItem
{
    public int Key;
    public int[] Values;

    [GpuDeviceFunction]
    public int GetKey() => Key;

    [GpuDeviceFunction]
    public int NextKey() => ++Key;
}

/// <summary>Elements that contain a reference.</summary>
[InlineArray(2)]
public partial struct KeyedItems
{
    private KeyedItem _element;

    [UnscopedRef]
    [GpuDeviceFunction]
    public ref int KeyAt(int i)
    {
        return ref this[i].Key;
    }
}

public ref partial struct ItemCursor
{
    public Span<int> Data;
    public KeyedItems Items;
    public int Position;

    [UnscopedRef]
    public ref int SecondKey
    {
        [GpuDeviceFunction]
        get { return ref Items[1].Key; }
    }

    [GpuDeviceFunction]
    public static ref int KeyOf(ref KeyedItems items, int i)
    {
        return ref items[i].Key;
    }

    [GpuDeviceFunction]
    public static ref int KeyOfALocal(ref KeyedItems items, int i)
    {
        ref KeyedItem item = ref items[i];
        return ref item.Key;
    }

    // Reads an element, and refers to the data
    [GpuDeviceFunction]
    public static ref int DataAtTheFirstKey(ref ItemCursor c)
    {
        return ref c.Data[c.Items[0].Key];
    }
}

/// <summary>A field of a private type, which the frame of another function cannot keep.</summary>
public ref partial struct HiddenValueCursor
{
    public Span<int> Data;
    private Hidden _hidden;

    public readonly int Value => _hidden.Value;

    [UnscopedRef]
    public ref int ValueReference
    {
        [GpuDeviceFunction]
        get { return ref _hidden.Value; }
    }

    private struct Hidden
    {
        public int Value;
    }
}

/// <summary>Every function is reported at its parameter c: the change is lost when the CPU paths resume.</summary>
[SkipSnapshotConsistency("Analyzer-only case")]
public static partial class LostParameterKernels
{
    // A path of fields cannot name one element, so the whole array comes again
    [GpuDeviceFunction]
    public static int ElementWithAReferenceAssigned(ItemCursor c)
    {
        c.Items[1].Key = 9;
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ElementWithAReferenceChangedByItsMethod(ItemCursor c)
    {
        c.Position = c.Items[1].NextKey();
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ElementWithAReferenceAssignedThroughASpan(ItemCursor c)
    {
        Span<KeyedItem> items = c.Items;
        items[1].Key = 9;
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ElementWithAReferenceAssignedInALoop(ItemCursor c)
    {
        foreach (ref KeyedItem item in c.Items)
        {
            item.Key = 9;
        }

        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    // A function that gives a reference to an element back writes nothing itself: its caller does
    [GpuDeviceFunction]
    public static int ElementAssignedThroughAFunction(ItemCursor c)
    {
        ItemCursor.KeyOf(ref c.Items, 1) = 9;
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ElementAssignedThroughAFunctionWithALocal(ItemCursor c)
    {
        ItemCursor.KeyOfALocal(ref c.Items, 1) = 9;
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ElementAssignedThroughAMethod(ItemCursor c)
    {
        c.Items.KeyAt(1) = 9;
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ElementAssignedThroughAProperty(ItemCursor c)
    {
        c.SecondKey = 9;
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ElementAssignedThroughALocalFunction(ItemCursor c)
    {
        static ref int KeyOf(ref KeyedItems items)
        {
            return ref items[1].Key;
        }

        KeyOf(ref c.Items) = 9;
        Gpu.SyncThreads();
        return c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int HiddenValueAssignedThroughAProperty(HiddenValueCursor c)
    {
        c.ValueReference = 9;
        Gpu.SyncThreads();
        return c.Value;
    }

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

    // The array comes again from the argument, which nothing changes, and the frame keeps the value beside it
    [GpuDeviceFunction]
    public static int ValueBesideElementsWithAReference(ItemCursor c)
    {
        c.Position = c.Items[0].Key;
        Gpu.SyncThreads();
        return c.Position + c.Items[1].Key + c.Items[1].Values[0];
    }

    // The function gives a reference to the data back, not to the element that it reads
    [GpuDeviceFunction]
    public static int ValueBesideAFunctionThatReadsAnElement(ItemCursor c)
    {
        c.Position = 3;
        ItemCursor.DataAtTheFirstKey(ref c) = 9;
        Gpu.SyncThreads();
        return c.Position + c.Items[1].Key;
    }

    // GetKey is not readonly, but it writes nothing
    [GpuDeviceFunction]
    public static int ValueBesideAMethodOfAnElement(ItemCursor c)
    {
        c.Position = c.Items[0].GetKey();
        Gpu.SyncThreads();
        return c.Position + c.Items[1].Key;
    }

    [GpuDeviceFunction]
    public static int ValueBesideALoopOverTheElements(ItemCursor c)
    {
        foreach (KeyedItem item in c.Items)
        {
            c.Position += item.Key;
        }

        Gpu.SyncThreads();
        return c.Position;
    }
}
