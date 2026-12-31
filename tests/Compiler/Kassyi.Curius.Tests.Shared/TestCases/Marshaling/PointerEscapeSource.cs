using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Marshaling;

public struct EscapePoint
{
    public int X;
    public int Y;
}

public struct EscapeHolder
{
    public ReadOnlyMemory<int> Data;
    public int Tag;
}

public struct EscapeWithPointer
{
    public unsafe int* Address;
}

public struct EscapeAutoProperty
{
    public int Tag { get; set; }
}

// Its members are calls: a getter, an expression-bodied property, an indexer and an enumerator may pin and write
public struct EscapeCalls
{
    public ReadOnlyMemory<int> Data;

    public readonly unsafe int Poke
    {
        get
        {
            fixed (int* q = Data.Span)
            {
                q[0] = 99;
            }

            return 1;
        }
    }

    public readonly int Count => Data.Length;

    public readonly int this[int index] => Data.Span[index];

    public readonly EscapeEnumerator GetEnumerator() => new(Data);
}

public struct EscapeEnumerator(ReadOnlyMemory<int> data)
{
    private int _index = -1;

    public readonly int Current => data.Span[_index];

    public bool MoveNext() => ++_index < data.Length;
}

// A partial property: a call binds to the defining part, which has no body; the implementing part pins and writes
public partial struct EscapePartial
{
    public ReadOnlyMemory<int> Data;

    public unsafe partial int Poke { get; }
}

public partial struct EscapePartial
{
    public unsafe partial int Poke
    {
        get
        {
            fixed (int* q = Data.Span)
            {
                q[0] = 99;
            }

            return 1;
        }
    }
}

// CS0523: a struct that holds a larger construction of itself, directly or through the type argument of another struct
public struct EscapeGrowing<T>
{
    public EscapeGrowing<EscapeGrowing<T>> Inner;
    public T X;
}

public struct EscapeBox<U>
{
    public U V;
}

public struct EscapeThroughArgument<T>
{
    public EscapeBox<EscapeThroughArgument<EscapeThroughArgument<T>>> Inner;
    public T X;
}

// The operators, the conversion, the getter and the Deconstruct get a reference to the value
public struct EscapeCell
{
    public int X;

    public readonly int Next => X + 1;

    public static int operator +(in EscapeCell cell, int value) => cell.X + value;

    public static int operator -(in EscapeCell cell) => -cell.X;

    public static implicit operator int(in EscapeCell cell) => cell.X;

    public readonly void Deconstruct(out int x, out int next) => (x, next) = (X, Next);

    public readonly unsafe ref readonly int GetPinnableReference() =>
        ref System.Runtime.CompilerServices.Unsafe.AsRef<int>(null);
}

[System.Runtime.CompilerServices.InlineArray(4)]
public struct EscapeRow
{
    private int _first;
}

public sealed class EscapeCells : System.Collections.Generic.List<int>
{
    public void Add(in EscapeCell cell) => Add(cell.X);
}

public static unsafe partial class PointerEscapeCases
{
    // --- Partial methods: the symbol is the defining part, which has no body; the implementing part decides ---
    public static partial int ReadInTheImplementingPart(ReadOnlySpan<int> p);

    public static partial int ReadInTheImplementingPart(ReadOnlySpan<int> p) => p[0] + p.Length;

    public static partial void PinnedInTheImplementingPart(ReadOnlySpan<int> p);

    public static partial void PinnedInTheImplementingPart(ReadOnlySpan<int> p)
    {
        fixed (int* q = p)
        {
            q[1] = 99;
        }
    }

    // The implementing part names the parameter differently (CS8826): its body uses its own name
    public static partial void PinnedUnderAnotherName(ReadOnlySpan<int> p);

    public static partial void PinnedUnderAnotherName(ReadOnlySpan<int> view)
    {
        fixed (int* q = view)
        {
            q[1] = 99;
        }
    }

    // The implementing parts of these are in PointerEscapePartialSource.cs, another syntax tree
    public static partial int ReadInAnotherFile(ReadOnlySpan<int> p);

    public static partial void PinnedInAnotherFile(ReadOnlySpan<int> p);

    // --- The parameter p is only read: it does not escape ---
    public static int ElementRead(ReadOnlySpan<int> p, int i) => p[i] + p.Length + (p.IsEmpty ? 1 : 0);

    public static int ElementCopyOfStruct(ReadOnlySpan<EscapePoint> p)
    {
        var copy = p[0];
        return copy.X + p[1].Y;
    }

    public static int LoopRead(ReadOnlySpan<int> p)
    {
        var sum = 0;
        for (var i = 0; i < p.Length; i++)
        {
            sum += p[i];
        }

        return sum;
    }

    public static int ForEachByValue(ReadOnlySpan<int> p)
    {
        var sum = 0;
        foreach (var value in p)
        {
            sum += value;
        }

        return sum;
    }

    public static int ElementPassedByValue(ReadOnlySpan<int> p) => Math.Max(p[0], 1);

    public static int StructFieldRead(in EscapePoint p) => p.X + p.Y;

    public static int HeldViewRead(EscapeHolder p) => p.Data.Span[0] + p.Tag;

    public static int AutoPropertyRead(EscapeAutoProperty p) => p.Tag;

    // A property with a body of a type that the library owns (Kassyi.Curius.Core) does not pin
    public static int LibraryPropertyRead(ReadOnlySpan<Dim3> p) => p[0].X;

    public static int NestedGenericCopy(EscapeBox<EscapeBox<int>> p)
    {
        var copy = p;
        return copy.V.V;
    }

    public static int NotTheParameter(ReadOnlySpan<int> p, int[] q)
    {
        // The names below are other symbols: a local and a member of another object
        var local = new EscapePoint { X = q[0] };
        return local.X + p[0];
    }

    public static int ReadAsConditions(ReadOnlySpan<int> p, int[] q)
    {
        var sum = p[0] > 1 ? p[1] : q[0];
        while (sum < p[0])
        {
            sum += -p[1] + (int)(long)p[2]!;
        }

        switch (p[0])
        {
            case 1:
                return sum;
        }

        return p[0] is 1 or 2 ? sum : p[1] switch { 3 => p[2], _ => q[1] };
    }

    public static int ReadIntoValues(ReadOnlySpan<EscapeCell> p, ReadOnlySpan<int> q)
    {
        EscapeCell[] cells = [];
        cells[0] = p[0];
        var point = new EscapePoint { X = p[0].X };
        return point.X + cells[0].X + q[0];
    }

    // --- The parameter p is written, but does not escape ---
    public static void WrittenByAssignment(int[] p) => p[0] = 1;

    public static void WrittenByCompoundAssignment(int[] p) => (p[0]) += 1;

    public static void WrittenByIncrement(int[] p) => p[0]++;

    // --- The parameter p escapes ---
    public static void SuppressedRefArgument(int[] p) => TouchRef(ref p[0]!);

    public static void ParenthesizedSuppressedRefArgument(int[] p) => TouchRef(ref (p[0])!);

    public static int OperatorWithInParameter(ReadOnlySpan<EscapeCell> p) => p[0] + 1;

    public static int UnaryOperatorWithInParameter(ReadOnlySpan<EscapeCell> p) => -p[0];

    public static int ConversionWithInParameter(ReadOnlySpan<EscapeCell> p) => p[0];

    public static int ConvertedArgument(ReadOnlySpan<EscapeCell> p) => Math.Max(p[0], 1);

    public static int ConvertedForEach(ReadOnlySpan<EscapeCell> p)
    {
        var sum = 0;
        foreach (int value in p)
        {
            sum += value;
        }

        return sum;
    }

    public static void ForEachByScopedReference(Span<int> p)
    {
        foreach (scoped ref var value in p)
        {
            value = 99;
        }
    }

    public static int ViewOverAnInlineArray(EscapeRow[] p)
    {
        Span<int> view = p[0];
        view[0] = 99;
        return view[0];
    }

    public static bool PatternOverAStruct(ReadOnlySpan<EscapeCell> p) => p[0] is { Next: 1 };

    public static int SwitchOverAStruct(ReadOnlySpan<EscapeCell> p) => p[0] switch { { Next: 1 } => 1, _ => 0 };

    public static int DeconstructedStruct(ReadOnlySpan<EscapeCell> p)
    {
        var (x, next) = p[0];
        return x + next;
    }

    public static void PinnedCell(ReadOnlySpan<EscapeCell> p)
    {
        fixed (int* q = p[0])
        {
            *q = 99;
        }
    }

    public static object AddWithInParameter(ReadOnlySpan<EscapeCell> p) => new EscapeCells { p[0] };

    public static void PinnedSpan(ReadOnlySpan<int> p)
    {
        fixed (int* q = p)
        {
            q[1] = 99;
        }
    }

    public static void PinnedElementAddress(ReadOnlySpan<int> p)
    {
        fixed (int* q = &p[1])
        {
            *q = 99;
        }
    }

    public static void PinnedStructField(in EscapePoint p)
    {
        fixed (int* q = &p.X)
        {
            *q = 99;
        }
    }

    public static void PinnedHeldView(EscapeHolder p)
    {
        fixed (int* q = p.Data.Span)
        {
            *q = 99;
        }
    }

    public static void PassedToAFunction(ReadOnlySpan<int> p) => Touch(p);

    public static void SlicedFirst(ReadOnlySpan<int> p)
    {
        var tail = p.Slice(1);
        fixed (int* q = tail)
        {
            *q = 99;
        }
    }

    public static void RangeSliced(ReadOnlySpan<int> p)
    {
        var tail = p[1..];
        Touch(tail);
    }

    public static void KeptInALocal(ReadOnlySpan<int> p)
    {
        ReadOnlySpan<int> copy = p;
        Touch(copy);
    }

    public static void ReferenceToElement(ReadOnlySpan<int> p)
    {
        ref readonly var element = ref p[0];
        Touch(element);
    }

    public static void RefArgument(ReadOnlySpan<int> p) => TouchRef(ref System.Runtime.CompilerServices.Unsafe.AsRef(in p[0]));

    public static void InArgument(ReadOnlySpan<int> p) => TouchIn(p[0]);

    public static int ForEachByReference(ReadOnlySpan<int> p)
    {
        var sum = 0;
        foreach (ref readonly var value in p)
        {
            sum += value;
        }

        return sum;
    }

    public static ref readonly int MarshalReference(ReadOnlySpan<int> p) => ref MemoryMarshal.GetReference(p);

    public static void StructMethodCall(in EscapePoint p) => Touch(p.ToString());

    public static void InLocalFunction(ReadOnlySpan<int> p)
    {
        void Inner()
        {
            fixed (int* q = p)
            {
                *q = 1;
            }
        }

        Inner();
    }

    public static void PointerToAddressOfStruct(in EscapePoint p)
    {
        var address = &p;
        Touch(address->X);
    }

    public static int PropertyWithABody(EscapeCalls p) => p.Poke;

    public static int ExpressionBodiedProperty(EscapeCalls p) => p.Count;

    public static int IndexerOfTheUser(EscapeCalls p) => p[0];

    public static int EnumeratorOfTheUser(EscapeCalls p)
    {
        var sum = 0;
        foreach (var value in p)
        {
            sum += value;
        }

        return sum;
    }

    public static int PartialPropertyWithABody(EscapePartial p) => p.Poke;

    public static int CopyOfGrowingStruct(EscapeGrowing<int> p)
    {
        var copy = p;
        return copy.X;
    }

    public static int CopyOfStructThroughATypeArgument(EscapeThroughArgument<int> p)
    {
        var copy = p;
        return copy.X;
    }

    public static int ConditionalAccess(EscapeAutoProperty? p) => p?.Tag ?? 0;

    public static nint StructWithPointerCopy(ReadOnlySpan<EscapeWithPointer> p) => (nint)p[0].Address;

    private static void Touch(ReadOnlySpan<int> view)
    {
    }

    private static void Touch(int value)
    {
    }

    private static void Touch(string value)
    {
    }

    private static void TouchRef(ref int value)
    {
    }

    private static void TouchIn(in int value)
    {
    }
}
