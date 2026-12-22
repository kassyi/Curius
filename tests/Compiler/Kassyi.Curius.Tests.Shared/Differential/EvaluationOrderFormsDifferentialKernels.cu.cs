#nullable enable
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct with a field, as an element of an array.</summary>
public struct EvalOrderFormHolder
{
    public int X;
}

/// <summary>A struct whose fields have the names of an array length and of a collection count.</summary>
public struct EvalOrderFormLengthAndCount
{
    public int Length;
    public int Count;
}

/// <summary>A packed struct with a field named Length at an odd offset.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct EvalOrderFormPackedLength
{
    public byte Head;
    public EvalOrderFormLengthAndCount Length;
}

/// <summary>A packed struct with a tuple of elements named Length and Count at an odd offset.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct EvalOrderFormPackedCounts
{
    public byte Head;
    public (int Length, int Count) T;
}

/// <summary>A packed struct with a tuple whose array element is named Count at an odd offset.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct EvalOrderFormPackedArray
{
    public byte Head;
    public (int Start, int[] Count) T;
}

/// <summary>
/// More forms whose result depends on the order in which C# evaluates a target, a value and a check: an increment of
/// an element whose index moves on, a compound assignment to a field of an element, a chained assignment, a tuple
/// swap, the check of an element out of range beside a division by zero, and a nested division whose two operands
/// throw different exceptions. Each device function holds one form and each kernel calls it once on one thread and
/// writes the result to <c>o</c>, so the C# of the device function alone defines the result.
/// </summary>
#pragma warning disable CS8602, CS8604 // C#: NullReferenceException on a null array, which the tests check
#pragma warning disable CS1717, IDE0059 // The forms write their target twice on purpose
public static partial class EvaluationOrderFormsDifferentialKernels
{
    // --- An increment of an element: the array, then the index (which moves on), then the check and the increment ---

    // The element named by the old index is incremented and r is its old value
    [GpuDeviceFunction]
    private static int PostIncrementElement(int[]? a, int[] ks)
    {
        int r = a[ks[0]++]++;
        return r * 1000 + a[0] * 100 + a[1] * 10 + ks[0];
    }

    [GpuKernel]
    public static void PostIncrementElementKernel(int[] o, int[]? a, int[] ks) => o[0] = PostIncrementElement(a, ks);

    // The element named by the old index is incremented and r is its new value
    [GpuDeviceFunction]
    private static int PreIncrementElement(int[]? a, int[] ks)
    {
        int r = ++a[ks[0]++];
        return r * 1000 + a[0] * 100 + a[1] * 10 + ks[0];
    }

    [GpuKernel]
    public static void PreIncrementElementKernel(int[] o, int[]? a, int[] ks) => o[0] = PreIncrementElement(a, ks);

    // The same as a statement, whose value is discarded
    [GpuDeviceFunction]
    private static int PostIncrementElementStatement(int[]? a, int[] ks)
    {
        a[ks[0]++]++;
        return a[0] * 100 + a[1] * 10 + ks[0];
    }

    [GpuKernel]
    public static void PostIncrementElementStatementKernel(int[] o, int[]? a, int[] ks) =>
        o[0] = PostIncrementElementStatement(a, ks);

    // --- A compound assignment to a field of an element: the element is checked, the field read, then the value ---

    // A null array throws before the division
    [GpuDeviceFunction]
    private static int FieldOfElementCompoundDivision(EvalOrderFormHolder[]? a, int i, int x, int y)
    {
        a[i].X += x / y;
        return a[i].X;
    }

    [GpuKernel]
    public static void FieldOfElementCompoundDivisionKernel(int[] o, EvalOrderFormHolder[]? a, int i, int x, int y) =>
        o[0] = FieldOfElementCompoundDivision(a, i, x, y);

    // The field is read before the value writes it
    [GpuDeviceFunction]
    private static int FieldOfElementCompoundValueWritesField(EvalOrderFormHolder[] a, int i)
    {
        a[i].X += (a[i].X = 5);
        return a[i].X;
    }

    [GpuKernel]
    public static void FieldOfElementCompoundValueWritesFieldKernel(int[] o, EvalOrderFormHolder[] a, int i) =>
        o[0] = FieldOfElementCompoundValueWritesField(a, i);

    // The element is named by the old index and the value reads the new one
    [GpuDeviceFunction]
    private static int FieldOfElementCompoundIndexMovesOn(EvalOrderFormHolder[] a, int[] ks)
    {
        a[ks[0]++].X += ks[0];
        return a[0].X * 100 + a[1].X * 10 + ks[0];
    }

    [GpuKernel]
    public static void FieldOfElementCompoundIndexMovesOnKernel(int[] o, EvalOrderFormHolder[] a, int[] ks) =>
        o[0] = FieldOfElementCompoundIndexMovesOn(a, ks);

    // --- A chained assignment: the outer target, then the inner target, then the value, then the stores inside out ---

    // Appends tag to the decimal digits of t[0] and returns value
    [GpuDeviceFunction]
    private static int Mark(int[] t, int tag, int value)
    {
        t[0] = t[0] * 10 + tag;
        return value;
    }

    // The marks are made in the order 1, 2, 3
    [GpuDeviceFunction]
    private static int ChainedAssignmentOrder(int[] a, int[] t, int x)
    {
        a[Mark(t, 1, 0)] = a[Mark(t, 2, 1)] = Mark(t, 3, x);
        return t[0] * 100 + a[0] * 10 + a[1];
    }

    [GpuKernel]
    public static void ChainedAssignmentOrderKernel(int[] o, int[] a, int[] t, int x) =>
        o[0] = ChainedAssignmentOrder(a, t, x);

    // The inner element is stored before the null check of the outer array
    [GpuDeviceFunction]
    private static int ChainedAssignmentNullOuter(int[]? a, int[] b, int x, int y)
    {
        a[0] = b[0] = x / y;
        return 0;
    }

    [GpuKernel]
    public static void ChainedAssignmentNullOuterKernel(int[] o, int[]? a, int[] b, int x, int y) =>
        o[0] = ChainedAssignmentNullOuter(a, b, x, y);

    // Both targets are named before the value moves k on
    [GpuDeviceFunction]
    private static int ChainedAssignmentValueMovesIndex(int[] a, int k)
    {
        a[k] = a[k + 1] = k++;
        return a[0] * 1000 + a[1] * 100 + a[2] * 10 + k;
    }

    [GpuKernel]
    public static void ChainedAssignmentValueMovesIndexKernel(int[] o, int[] a, int k) =>
        o[0] = ChainedAssignmentValueMovesIndex(a, k);

    // --- A deconstruction: the targets from left to right, then the values, then the stores from left to right ---

    [GpuDeviceFunction]
    private static int TupleSwap(int[] a, int i, int j)
    {
        (a[i], a[j]) = (a[j], a[i]);
        return a[0] * 10000 + a[1] * 100 + a[2];
    }

    [GpuKernel]
    public static void TupleSwapKernel(int[] o, int[] a, int i, int j) => o[0] = TupleSwap(a, i, j);

    // The targets are named before the values read the index
    [GpuDeviceFunction]
    private static int TupleSwapIndexMovesOn(int[] a, int[] ks)
    {
        (a[ks[0]++], a[ks[0]]) = (a[ks[0]], a[ks[0] - 1]);
        return a[0] * 10000 + a[1] * 100 + a[2];
    }

    [GpuKernel]
    public static void TupleSwapIndexMovesOnKernel(int[] o, int[] a, int[] ks) => o[0] = TupleSwapIndexMovesOn(a, ks);

    // --- An element out of range beside a division by zero ---

    // A compound assignment checks the element before the value
    [GpuDeviceFunction]
    private static int OutOfRangeElementCompoundDivision(int[] a, int i, int x, int y)
    {
        a[i] += x / y;
        return a[0];
    }

    [GpuKernel]
    public static void OutOfRangeElementCompoundDivisionKernel(int[] o, int[] a, int i, int x, int y) =>
        o[0] = OutOfRangeElementCompoundDivision(a, i, x, y);

    // A simple assignment to a field of an element checks the element before the value
    [GpuDeviceFunction]
    private static int OutOfRangeFieldOfElementDivision(EvalOrderFormHolder[] a, int i, int x, int y)
    {
        a[i].X = x / y;
        return a[0].X;
    }

    [GpuKernel]
    public static void OutOfRangeFieldOfElementDivisionKernel(int[] o, EvalOrderFormHolder[] a, int i, int x, int y) =>
        o[0] = OutOfRangeFieldOfElementDivision(a, i, x, y);

    // A simple assignment to an element checks the element after the value
    [GpuDeviceFunction]
    private static int OutOfRangeElementDivision(int[] a, int i, int x, int y)
    {
        a[i] = x / y;
        return a[0];
    }

    [GpuKernel]
    public static void OutOfRangeElementDivisionKernel(int[] o, int[] a, int i, int x, int y) =>
        o[0] = OutOfRangeElementDivision(a, i, x, y);

    // --- A nested division whose operands throw different exceptions: the left operand runs first ---

    [GpuDeviceFunction]
    private static int NestedDivisionOrder(int[]? a, int x, int y) => (x / y) / (a[0] / x);

    [GpuKernel]
    public static void NestedDivisionOrderKernel(int[] o, int[]? a, int x, int y) =>
        o[0] = NestedDivisionOrder(a, x, y);

    // --- Fields named Length and Count, which are not the length of an array ---

    [GpuDeviceFunction]
    private static int AddFive(ref int value)
    {
        value += 5;
        return value;
    }

    // Each read of a field comes before the AddFive to its right writes Count
    [GpuDeviceFunction]
    private static int LengthFieldCompound(int length, int count)
    {
        EvalOrderFormLengthAndCount s = default;
        s.Length = length;
        s.Count = count;
        s.Length += AddFive(ref s.Count);
        return s.Length * 100 + s.Count + (s.Count + AddFive(ref s.Count)) * 1000;
    }

    [GpuKernel]
    public static void LengthFieldCompoundKernel(int[] o, int x, int y) => o[0] = LengthFieldCompound(x, y);

    [GpuDeviceFunction]
    private static int SumOfFields(EvalOrderFormLengthAndCount value) => value.Length + value.Count;

    // The field at the odd offset is read as a whole for the argument
    [GpuDeviceFunction]
    private static int UnalignedLengthField(int length, int count)
    {
        EvalOrderFormPackedLength p = default;
        p.Length.Length = length;
        p.Length.Count = count;
        return SumOfFields(p.Length) * 100 + p.Length.Length;
    }

    [GpuKernel]
    public static void UnalignedLengthFieldKernel(int[] o, int x, int y) => o[0] = UnalignedLengthField(x, y);

    // --- Tuple elements named Length and Count, whose fields are Item1 and Item2 ---

    [GpuDeviceFunction]
    private static int AddHundredToBoth(ref EvalOrderFormPackedCounts p)
    {
        p.T.Length += 100;
        p.T.Count += 100;
        return 7;
    }

    // The element is read before the call to its right writes it
    [GpuDeviceFunction]
    private static int UnalignedTupleCompound(int length, int count)
    {
        EvalOrderFormPackedCounts p = default;
        p.T.Length = length;
        p.T.Count = count;
        p.T.Length += AddHundredToBoth(ref p);
        return p.T.Length * 1000 + p.T.Count;
    }

    [GpuKernel]
    public static void UnalignedTupleCompoundKernel(int[] o, int x, int y) => o[0] = UnalignedTupleCompound(x, y);

    [GpuDeviceFunction]
    private static int FirstPlusLength(int[] values) => values[0] + values.Length;

    // The array at the odd offset is read for an element, its length, a foreach and an argument
    [GpuKernel]
    public static void UnalignedTupleArrayKernel(int[] o, int[] a, int x)
    {
        EvalOrderFormPackedArray p = default;
        p.T = (x, a);
        int sum = 0;
        foreach (int value in p.T.Count)
        {
            sum += value;
        }

        o[0] = p.T.Start * 10000 + p.T.Count[1] * 1000 + p.T.Count.Length * 100 + sum * 10 + FirstPlusLength(p.T.Count);
    }

    [GpuDeviceFunction]
    private static int TupleWith(int length, int count)
    {
        (int Length, int Count) t = (length, count);
        var u = t with { Count = 5 };
        return t.Count * 100 + u.Length * 10 + u.Count;
    }

    [GpuKernel]
    public static void TupleWithKernel(int[] o, int x, int y) => o[0] = TupleWith(x, y);
}
