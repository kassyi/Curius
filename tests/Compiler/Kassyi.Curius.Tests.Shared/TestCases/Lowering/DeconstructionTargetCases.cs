#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace DeconstructionCases;

public struct TargetCell
{
    public int F;

    public int? N;

    public int? NullableProp
    {
        get => N;
        set => N = value;
    }

    public int Prop
    {
        get => F;
        set => F = value;
    }

    public int this[int key]
    {
        get => F + key;
        set => F = value - key;
    }
}

public readonly struct TargetTruth
{
    public static TargetTruth operator &(TargetTruth left, TargetTruth right) => left;

    public static TargetTruth operator |(TargetTruth left, TargetTruth right) => left;

    public static bool operator true(TargetTruth value) => true;

    public static bool operator false(TargetTruth value) => false;
}

[InlineArray(2)]
public struct TargetBuffer
{
    private int _element0;
}

public class TargetHolder
{
    private int _field;

    public ref int RefProp => ref _field;
}

// Every method with a body holds one deconstruction whose first target is the form under test and whose second is x
public static unsafe class TargetCases
{
    private static int s_static;

    private static ref int StaticRefProp => ref s_static;

    private static ref int Slot(ref int slot) => ref slot;

    private static ref TargetCell CellSlot(ref TargetCell cell) => ref cell;

    public static void LocalTarget()
    {
        int a = 0;
        int x;
        (a, x) = (1, 2);
    }

    public static void ParameterTarget(int p)
    {
        int x;
        (p, x) = (1, 2);
    }

    public static void RefParameterTarget(ref int p)
    {
        int x;
        (p, x) = (1, 2);
    }

    public static void DiscardTarget()
    {
        int x;
        (_, x) = (1, 2);
    }

    public static void DeclarationTarget()
    {
        int x;
        (var d, x) = (1, 2);
    }

    public static void ParenthesizedLocalTarget()
    {
        int a = 0;
        int x;
        ((a), x) = (1, 2);
    }

    public static void NullForgivingTarget()
    {
        string? s = null;
        string x;
        // The ! is the form under test: a wrapper that the classifier and the spiller look through. It also keeps
        // the nullable warning off, as s is a string? that holds null
        (s!, x) = ("a", "b");
    }

    public static void RefLocalTarget()
    {
        int a = 0;
        ref int r = ref a;
        int x;
        (r, x) = (1, 2);
    }

    public static void FieldOfLocalTarget()
    {
        TargetCell cell = default;
        int x;
        (cell.F, x) = (1, 2);
    }

    public static void StaticFieldTarget()
    {
        int x;
        (s_static, x) = (1, 2);
    }

    public static void PropertyOfLocalTarget()
    {
        TargetCell cell = default;
        int x;
        (cell.Prop, x) = (1, 2);
    }

    public static void ArrayElementTarget(int[] arr)
    {
        int x;
        (arr[0], x) = (1, 2);
    }

    public static void FieldOfArrayElementTarget(TargetCell[] cells)
    {
        int x;
        (cells[0].F, x) = (1, 2);
    }

    public static void PropertyOfArrayElementTarget(TargetCell[] cells)
    {
        int x;
        (cells[0].Prop, x) = (1, 2);
    }

    public static void IndexerOfLocalTarget()
    {
        TargetCell cell = default;
        int x;
        (cell[1], x) = (1, 2);
    }

    public static void InlineArrayElementTarget()
    {
        TargetBuffer buffer = default;
        int x;
        (buffer[0], x) = (1, 2);
    }

    public static void PointerIndirectionTarget(int* p)
    {
        int x;
        (*p, x) = (1, 2);
    }

    public static void PointerElementTarget(int* p)
    {
        int x;
        (p[1], x) = (1, 2);
    }

    public static void PointerMemberTarget(TargetCell* p)
    {
        int x;
        (p->F, x) = (1, 2);
    }

    public static void SpanElementTarget(Span<int> v)
    {
        int x;
        (v[0], x) = (1, 2);
    }

    public static void FieldOfSpanElementTarget(Span<TargetCell> v)
    {
        int x;
        (v[0].F, x) = (1, 2);
    }

    public static void RefCallTarget()
    {
        int slot = 0;
        int x;
        (Slot(ref slot), x) = (1, 2);
    }

    public static void FieldOfRefCallTarget()
    {
        TargetCell cell = default;
        int x;
        (CellSlot(ref cell).F, x) = (1, 2);
    }

    public static void RefConditionalTarget(bool c)
    {
        int a = 0;
        int b = 0;
        int x;
        ((c ? ref a : ref b), x) = (1, 2);
    }

    public static void RefPropertyNameTarget()
    {
        int x;
        (StaticRefProp, x) = (1, 2);
    }

    public static void RefPropertyMemberTarget(TargetHolder holder)
    {
        int x;
        (holder.RefProp, x) = (1, 2);
    }

    public static void SetterOfRefCallTarget()
    {
        TargetCell cell = default;
        int x;
        (CellSlot(ref cell).Prop, x) = (1, 2);
    }

    public static void SetterOfSpanElementTarget(Span<TargetCell> v)
    {
        int x;
        (v[0].Prop, x) = (1, 2);
    }

    public static void IndexerOfRefCallTarget()
    {
        TargetCell cell = default;
        int x;
        (CellSlot(ref cell)[1], x) = (1, 2);
    }

    // One assignment that is no deconstruction in each of these
    public static void CoalesceOfAField(Span<TargetCell> v) => v[0].N ??= 1;

    public static void CoalesceOfAComputedProperty(TargetCell[] cells) => cells[0].NullableProp ??= 1;

    public static void AssignmentOfATupleLiteral((int, int)[] pairs) => pairs[0] = (1, 2);

    public static void AssignmentOfAUserDefinedAnd(TargetTruth[] truths) => truths[0] = truths[1] && truths[2];

    public static void AssignmentOfABoolAnd(bool[] flags) => flags[0] = flags[1] && flags[2];

    public static void CompoundAssignment(int[] arr) => arr[0] += 1;

    public static void NullForgivingArrayElementTarget(int[] arr, int i)
    {
        int x;
        (arr[i++]!, x) = (1, 2);
    }

    public static void ParenthesizedNullForgivingArrayElementTarget(int[] arr, int i)
    {
        int x;
        ((arr[i++])!, x) = (1, 2);
    }

    public static void NullForgivingParenthesizedArrayElementTarget(int[] arr, int i)
    {
        int x;
        ((arr[i++]!), x) = (1, 2);
    }

    public static void NullForgivingFieldOfArrayElementTarget(TargetCell[] cells, int i)
    {
        int x;
        (cells[i++].F!, x) = (1, 2);
    }

    public static void FieldOfNullForgivingArrayElementTarget(TargetCell[] cells, int i)
    {
        int x;
        (cells[i++]!.F, x) = (1, 2);
    }

    public static void NullForgivingPointerIndirectionTarget(int* p)
    {
        int x;
        ((*p++)!, x) = (1, 2);
    }

    public static void NullForgivingPointerMemberTarget(TargetCell* p)
    {
        int x;
        (p++->F!, x) = (1, 2);
    }

    public static void NullForgivingRefCallTarget()
    {
        int slot = 0;
        int x;
        (Slot(ref slot)!, x) = (1, 2);
    }

    public static void NullForgivingLocalTarget()
    {
        int a = 0;
        int x;
        (a!, x) = (1, 2);
    }

    public static void NestedTuple()
    {
        int a = 0;
        int b = 0;
        int x;
        ((a, b), x) = ((1, 2), 3);
    }
}
