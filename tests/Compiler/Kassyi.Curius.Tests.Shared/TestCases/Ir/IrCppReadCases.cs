#nullable enable
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace IrCppCases;

public struct IrReadInner
{
    public int Value;
    public int[] Data;
}

public struct IrReadOuter
{
    public IrReadInner Inner;
    public int Count;
    public int[] Items;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct IrReadPacked
{
    public byte Tag;
    public int Value;
}

public static class IrReadStatics
{
    public static readonly int Seed = 3;
}

// The receiver of an instance device function is read through this, written or not
public partial struct IrReadCounter
{
    public int Total;
    public readonly int[] Buckets;

    public IrReadCounter(int total, int[] buckets)
    {
        Total = total;
        Buckets = buckets;
    }

    [GpuDeviceFunction] public int ImplicitField() => Total + 1;
    [GpuDeviceFunction] public int ExplicitField() => this.Total + 1;
    [GpuDeviceFunction] public int ThisElement(int i) => Buckets[i];
    [GpuDeviceFunction] public int ThisLength() => Buckets.Length;

    // this read as a value (the struct holds an array, so it is copied to a local and not returned)
    [GpuDeviceFunction]
    public int ThisValue()
    {
        var copy = this;
        return copy.Total;
    }

    [GpuDeviceFunction] public readonly int ReadonlyField() => Total;
    [GpuDeviceFunction] public int Get() => Total;

    // The receiver of a call read without this. is not the receiver of a field
    [GpuDeviceFunction] public int Twice() => Get() * 2;
}

// Each ! below is on an array that is declared nullable on purpose: the read of such an array gets a null check, and
// the check is what these cases test. The ! only silences the warning of C#; a parameter declared as int[] instead of
// int[]? would lose the check
public static class IrCppReadCases
{
    [GpuDeviceFunction] public static int Element(int[] a, int i) => a[i];
    [GpuDeviceFunction] public static int CheckedElement(int[]? a, int i) => a![i];
    [GpuDeviceFunction] public static int U64Element(int[] a, ulong i) => a[i];
    [GpuDeviceFunction] public static int CheckedU64Element(int[]? a, ulong i) => a![i];
    [GpuDeviceFunction] public static int NuintElement(int[] a, nuint i) => a[i];
    [GpuDeviceFunction] public static int UintElement(int[] a, uint i) => a[i];
    [GpuDeviceFunction] public static int LongElement(int[] a, long i) => a[i];
    [GpuDeviceFunction] public static int ByteIndex(int[] a, byte i) => a[i];
    [GpuDeviceFunction] public static int CharIndex(int[] a, char i) => a[i];
    [GpuDeviceFunction] public static int JaggedElement(int[][] a, int i, int j) => a[i][j];
    // Both arrays are checked: the site of the outer element is planned before the one inside its array
    [GpuDeviceFunction] public static int CheckedJaggedElement(int[]?[]? a, int i, int j) => a![i]![j];
    [GpuDeviceFunction] public static int ParenthesizedElement(int[] a, int i) => (a)[i];
    [GpuDeviceFunction] public static int NestedCheckedElements(int[]? a, int[]? b, int i) => a![b![i]];
    [GpuDeviceFunction] public static int ElementOfIndexOrRange(int[] a) => a[^1];

    [GpuDeviceFunction]
    public static int StackArrayElement(int i)
    {
        int[] s = new int[] { 1, 2, 3 };
        return s[i];
    }

    [GpuDeviceFunction] public static int StringElement(string[] a, int i) => a[i].Length;
    [GpuDeviceFunction] public static int Length(int[] a) => a.Length;
    [GpuDeviceFunction] public static int CheckedLength(int[]? a) => a!.Length;
    [GpuDeviceFunction] public static long LongLength(int[] a) => a.LongLength;
    [GpuDeviceFunction] public static int StructFields(IrReadOuter o) => o.Count + o.Inner.Value;
    [GpuDeviceFunction] public static int ElementField(IrReadOuter[] a, int i) => a[i].Count;
    [GpuDeviceFunction] public static int FieldElement(IrReadOuter o, int i) => o.Items[i];
    [GpuDeviceFunction] public static int FieldLength(IrReadOuter o) => o.Items.Length;
    [GpuDeviceFunction] public static int InParameterField(in IrReadOuter o) => o.Count;
    [GpuDeviceFunction] public static float VectorFields(Vector3 v) => v.X + v.Y + v.Z;
    [GpuDeviceFunction] public static float Vector4W(Vector4 v) => v.W;
    [GpuDeviceFunction] public static int PackedField(IrReadPacked p) => p.Value;
    [GpuDeviceFunction] public static int TupleField((int A, int B) t) => t.A;
    [GpuDeviceFunction] public static int StaticField() => IrReadStatics.Seed;

    [GpuDeviceFunction]
    public static int ConditionalReceiverField(bool c, IrReadOuter x, IrReadOuter y) => (c ? x : y).Count;

    // Both operands check: the site of the element, or of the array of Length, comes between the two division sites
    [GpuDeviceFunction] public static int SiteOrderElementDivision(int[]? a, int i, int p, int q) => a![i] / (p / q);
    [GpuDeviceFunction] public static int SiteOrderLengthDivision(int[]? a, int p, int q) => a!.Length / (p / q);

    // Roslyn has no operation for the indirection of a pointer: the receiver of the field is opaque
    [GpuDeviceFunction] public static unsafe int PointerMemberField(IrReadOuter* p) => p->Count;
}
