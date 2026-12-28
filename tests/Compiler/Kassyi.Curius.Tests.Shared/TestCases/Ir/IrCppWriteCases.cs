#nullable enable
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace IrCppCases;

public struct IrWriteInner { public int Value; public int[] Data; }

public struct IrWriteOuter
{
    public IrWriteInner Inner;
    public int Count;
    public int[] Items;
    public int Auto { get; set; }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct IrWritePacked { public byte Tag; public int Value; }

public enum IrWriteMode { None, Fast }

public partial struct IrWriteCounter
{
    public int Total;
    public int[] Buckets;
    [GpuDeviceFunction] public void ImplicitField(int v) { Total = v; }
    [GpuDeviceFunction] public void ExplicitField(int v) { this.Total = v; }
    [GpuDeviceFunction] public void ThisElement(int i, int v) { Buckets[i] = v; }
}

// Each ! is on an array declared nullable on purpose: the store then gets a null check
public static class IrCppWriteCases
{
    [GpuDeviceFunction] public static int Local(int v) { int x; x = v; return x; }
    [GpuDeviceFunction] public static int Parameter(int x, int v) { x = v; return x; }
    [GpuDeviceFunction] public static int ParenthesizedTarget(int x, int v) { (x) = v; return x; }
    [GpuDeviceFunction] public static void Element(int[] a, int i, int v) { a[i] = v; }
    [GpuDeviceFunction] public static void CheckedElement(int[]? a, int i, int v) { a![i] = v; }
    [GpuDeviceFunction] public static void U64Element(int[] a, ulong i, int v) { a[i] = v; }
    [GpuDeviceFunction] public static void CheckedU64Element(int[]? a, ulong i, int v) { a![i] = v; }
    [GpuDeviceFunction] public static void JaggedElement(int[][] a, int i, int j, int v) { a[i][j] = v; }
    [GpuDeviceFunction] public static int Field(IrWriteOuter o, int v) { o.Count = v; return o.Count; }
    [GpuDeviceFunction]
    public static int NestedField(IrWriteOuter o, int v) { o.Inner.Value = v; return o.Inner.Value; }
    [GpuDeviceFunction] public static void ElementField(IrWriteOuter[] a, int i, int v) { a[i].Count = v; }
    [GpuDeviceFunction] public static void FieldElement(IrWriteOuter o, int i, int v) { o.Items[i] = v; }
    [GpuDeviceFunction] public static int StructCopy(IrWriteInner s, IrWriteInner t) { s = t; return s.Value; }
    [GpuDeviceFunction] public static int ArrayVariable(int[] a, int[] b) { a = b; return a[0]; }
    [GpuDeviceFunction] public static int NullArray(int[]? a) { a = null; return 0; }
    [GpuDeviceFunction] public static int ArrayDefault(int[]? a) { a = default; return 0; }
    [GpuDeviceFunction] public static int Nullable(int? n, int v) { n = v; return 0; }
    [GpuDeviceFunction] public static int NullNullable(int? n) { n = null; return 0; }
    [GpuDeviceFunction] public static double Widened(double d, int v) { d = v; return d; }
    [GpuDeviceFunction] public static byte NarrowConstant(byte b) { b = 200; return b; }
    [GpuDeviceFunction] public static byte NarrowCast(byte b, int v) { b = (byte)v; return b; }
    [GpuDeviceFunction] public static int FloatToInteger(int x, float f) { x = (int)f; return x; }
    [GpuDeviceFunction] public static int Enum(IrWriteMode m) { m = IrWriteMode.Fast; return (int)m; }
    [GpuDeviceFunction] public static uint NegativeConstant(uint u) { u = unchecked((uint)-1); return u; }
    [GpuDeviceFunction] public static int Chained(int x, int y, int v) { x = y = v; return x + y; }
    [GpuDeviceFunction] public static long ChainedNarrow(long x, byte y, int v) { x = y = (byte)v; return x; }
    [GpuDeviceFunction] public static void ChainedElements(int[] a, int[] b, int v) { a[0] = b[0] = v; }
    [GpuDeviceFunction] public static int InCondition(bool b, bool c) { if (b = c) { return 1; } return 0; }
    [GpuDeviceFunction] public static int InWhile(bool b, bool c) { while (b = c) { return 1; } return 0; }
    [GpuDeviceFunction] public static int InReturn(int x, int v) { return x = v; }
    [GpuDeviceFunction] public static int InInitializer(int x, int v) { int y = x = v; return y; }
    [GpuDeviceFunction] public static int InIndex(int[] a, int i, int v) => a[i = v];
    [GpuDeviceFunction] public static int InShiftCount(int x, int n, int v) => x << (n = v);
    [GpuDeviceFunction] public static double InConvertedOperand(double d, int x, int v) => d + (x = v);
    [GpuDeviceFunction] public static long InPromotedOperand(uint u, int x, int v) => u + (x = v);
    [GpuDeviceFunction] public static int InCast(double d, double e) => (int)(d = e);
    [GpuDeviceFunction] public static int InBranches(bool c, int x, int y, int v) => c ? x = v : y = v;
    [GpuDeviceFunction] public static double InMixedBranches(bool c, int x, double y, int v) => c ? x = v : y = v;
    [GpuDeviceFunction] public static bool InLogical(bool a, bool b, bool c) => a && (b = c);
    [GpuDeviceFunction] public static int InNegation(int x, int v) => -(x = v);
    [GpuDeviceFunction] public static void Discard(int v) { _ = v; }
    [GpuDeviceFunction] public static void DiscardParenthesized(int v) { _ = (v); }
    [GpuDeviceFunction] public static void DiscardCheckedElement(int[]? a, int i) { _ = a![i]; }
    [GpuDeviceFunction] public static void DiscardDivision(int x, int y) { _ = x / y; }
    [GpuDeviceFunction] public static int DiscardAssignment(int x, int v) { _ = x = v; return x; }
    [GpuDeviceFunction] public static void DiscardNested(int v) { _ = _ = v; }
    [GpuDeviceFunction] public static int DiscardUsed(int v) { int x = _ = v; return x; }
    [GpuDeviceFunction] public static int DiscardInShiftCount(int x, int n) => x << (_ = n);
    [GpuDeviceFunction] public static double DiscardInOperand(double d, int v) => d + (_ = v);
    [GpuDeviceFunction] public static int DiscardInCast(double d) => (int)(_ = d);
    [GpuDeviceFunction] public static int AssignDiscard(int x, int v) { x = _ = v; return x; }
    [GpuDeviceFunction] public static void DiscardExpressionBody(int v) => _ = v;
    [GpuDeviceFunction] public static void ElementExpressionBody(int[] a, int v) => a[0] = v;
    [GpuDeviceFunction] public static int SiteOrder(int[]? a, int[]? b, int i) { a![b![i]] = i; return 0; }
    [GpuDeviceFunction] public static int SiteInOperand(int[]? a, int x, int y) => x / (a![0] = y);
    [GpuDeviceFunction] public static void RefParameter(ref int r, int v) { r = v; }
    [GpuDeviceFunction] public static void OutParameter(out int r, int v) { r = v; }
    [GpuDeviceFunction] public static void RefParameterField(ref IrWriteOuter o, int v) { o.Count = v; }
    [GpuDeviceFunction] public static void RefArrayParameter(ref int[] a, int[] b) { a = b; }
    [GpuDeviceFunction] public static void BothCheck(int[]? a, int x, int y) { a![0] = x / y; }
    // Left to the syntax route
    [GpuDeviceFunction] public static int ValueWritesIndex(int[] a, int k) { a[k] = k = 1; return k; }
    [GpuDeviceFunction] public static int AutoProperty(IrWriteOuter o, int v) { o.Auto = v; return o.Auto; }
    [GpuDeviceFunction] public static int PackedField(IrWritePacked p, int v) { p.Value = v; return p.Value; }
    [GpuDeviceFunction] public static int TupleField((int A, int B) t, int v) { t.A = v; return t.A; }
    [GpuDeviceFunction] public static int RefLocal(int x, int v) { ref int r = ref x; r = v; return x; }
    [GpuDeviceFunction] public static int RefRebind(int x, int y) { ref int r = ref x; r = ref y; return r; }
    [GpuDeviceFunction]
    public static int RefConditional(bool c, int x, int y, int v) { (c ? ref x : ref y) = v; return x; }
    [GpuDeviceFunction]
    public static int StackArrayElement(int v) { int[] s = new int[] { 1, 2 }; s[0] = v; return s[0]; }
    [GpuDeviceFunction] public static int DefaultValue(int x) { x = default; return x; }
}
