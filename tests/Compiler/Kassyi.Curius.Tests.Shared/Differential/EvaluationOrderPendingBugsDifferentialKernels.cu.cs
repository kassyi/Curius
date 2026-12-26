#nullable enable
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.Shared.Syntax;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Regression cases of forms of the order of evaluation that once differed from C#: #2822 (an array element assigned
/// from <c>&amp;&amp;</c> or <c>||</c> over operator macros is checked before the operands, so their exception or
/// writes are lost), #2783 (when two call arguments each check, the native CPU path can throw the later argument's
/// exception first) and #2978 (<c>q.GetValueOrDefault(d)</c> passed to an <c>in</c> parameter aliases <c>q</c> or
/// <c>d</c> on the native CPU and CUDA paths). Each device function holds one form and each kernel calls it once on
/// one thread.
/// </summary>
#pragma warning disable CS8602, CS8604 // C#: NullReferenceException on a null array, which the tests check
[SkipSnapshotConsistency("Pending bug verification")]
public static partial class EvaluationOrderPendingBugsDifferentialKernels
{
    // --- && and || over operator macros assigned to an element: C# runs the operands, then checks and stores ---

    // The right operand throws DivideByZeroException before the store checks a
    [GpuDeviceFunction]
    private static void AndRightThrows(TruthValue[]? a, int y)
    {
        a[0] = new TruthValue(1) && new TruthValue(100 / y);
    }

    [GpuKernel]
    public static void AndRightThrowsKernel(int[] o, TruthValue[]? a, int y)
    {
        AndRightThrows(a, y);
    }

    // 0 is not true, so the right operand runs and throws before the store checks a
    [GpuDeviceFunction]
    private static void OrRightThrows(TruthValue[]? a, int y)
    {
        a[0] = new TruthValue(0) || new TruthValue(100 / y);
    }

    [GpuKernel]
    public static void OrRightThrowsKernel(int[] o, TruthValue[]? a, int y)
    {
        OrRightThrows(a, y);
    }

    // The left operand writes o before the store checks a
    [GpuDeviceFunction]
    private static void AndLeftWrites(int[] o, TruthValue[]? a)
    {
        a[0] = OperatorMacroConditionalKernels.CountLeft(o, 0, 1) && new TruthValue(1);
    }

    [GpuKernel]
    public static void AndLeftWritesKernel(int[] o, TruthValue[]? a)
    {
        AndLeftWrites(o, a);
    }

    // The right operand writes o before the store checks a
    [GpuDeviceFunction]
    private static void AndRightWrites(int[] o, TruthValue[]? a)
    {
        a[0] = new TruthValue(1) && OperatorMacroConditionalKernels.Count(o, 0, 1);
    }

    [GpuKernel]
    public static void AndRightWritesKernel(int[] o, TruthValue[]? a)
    {
        AndRightWrites(o, a);
    }

    // The left operand writes o and is true, so the right operand does not run
    [GpuDeviceFunction]
    private static void OrLeftWrites(int[] o, TruthValue[]? a)
    {
        a[0] = OperatorMacroConditionalKernels.CountLeft(o, 0, 1) || new TruthValue(1);
    }

    [GpuKernel]
    public static void OrLeftWritesKernel(int[] o, TruthValue[]? a)
    {
        OrLeftWrites(o, a);
    }

    // 0 is not true, so the right operand runs and writes o before the store checks a
    [GpuDeviceFunction]
    private static void OrRightWrites(int[] o, TruthValue[]? a)
    {
        a[0] = new TruthValue(0) || OperatorMacroConditionalKernels.Count(o, 0, 1);
    }

    [GpuKernel]
    public static void OrRightWritesKernel(int[] o, TruthValue[]? a)
    {
        OrRightWrites(o, a);
    }

    // --- An element of a wrapped array receives the result: checked(a) and a! are a, so the right operand throws
    // DivideByZeroException before the store checks a ---

    [GpuKernel]
    public static void ElementTargetKernel(int[] o, TruthValue[]? a, int y)
    {
        a[0] = new TruthValue(1) & new TruthValue(100 / y);
    }

    // Only one operand checks, so the check of the element alone asks for the order
    [GpuKernel]
    public static void ElementTargetOneCheckKernel(int[] o, TruthValue[]? a, int y)
    {
        var one = new TruthValue(1);
        a[0] = one & new TruthValue(100 / y);
    }

    // An operand writes the index of the element, so the array and the index are evaluated before the operands; C#
    // still checks the element only at the store, after the right operand has thrown
    [GpuKernel]
    public static void ElementIndexWrittenKernel(int[] o, int y)
    {
        var sums = new TruthValue[2];
        int i = y == 0 ? 2 : 1;
        sums[i] = new TruthValue(i++ + y) & new TruthValue(100 / y);
        o[0] = i * 100 + sums[1].Value;
    }

    // The same with &&: T.false(left) is false, so the right operand runs before the store
    [GpuKernel]
    public static void ElementIndexWrittenAndKernel(int[] o, int y)
    {
        var sums = new TruthValue[2];
        int i = y == 0 ? 2 : 1;
        sums[i] = new TruthValue(i++ + y) && new TruthValue(100 / y);
        o[0] = i * 100 + sums[1].Value;
    }

    [GpuKernel]
    public static void CheckedArrayTargetKernel(int[] o, TruthValue[]? a, int y)
    {
        checked(a)[0] = new TruthValue(1) & new TruthValue(100 / y);
    }

    [GpuKernel]
    public static void ForgivenArrayTargetKernel(int[] o, TruthValue[]? a, int y)
    {
        // The null-forgiving operator is the form under test: a is null on purpose
        a![0] = new TruthValue(1) & new TruthValue(100 / y);
    }

    // --- Two call arguments that each check: C# evaluates them from left to right ---

    // Not symmetric in x and y, so swapped arguments show
    [GpuDeviceFunction]
    private static int AddTwo(int x, int y) => x * 10 + y;

    // The null check of a comes before the division
    [GpuDeviceFunction]
    private static int CallNullDivide(int[]? a, int i, int y) => AddTwo(a[i], 100 / y);

    [GpuKernel]
    public static void CallNullDivideKernel(int[] o, int[]? a, int i, int y) => o[0] = CallNullDivide(a, i, y);

    // The null check of a comes before the conversion of w, which divides
    [GpuDeviceFunction]
    private static int CallNullConversion(int[]? a, int i, int y)
    {
        var w = new ThrowingConversionWrap { V = y };
        return AddTwo(a[i], w);
    }

    [GpuKernel]
    public static void CallNullConversionKernel(int[] o, int[]? a, int i, int y) =>
        o[0] = CallNullConversion(a, i, y);

    // The mirrored form: the division comes before the null check of a
    [GpuDeviceFunction]
    private static int CallDivideNull(int[]? a, int i, int y) => AddTwo(100 / y, a[i]);

    [GpuKernel]
    public static void CallDivideNullKernel(int[] o, int[]? a, int i, int y) => o[0] = CallDivideNull(a, i, y);

    // --- The result of GetValueOrDefault passed to an in parameter: C# passes a copy ---

    // Writes the variable, then reads the in parameter
    [GpuDeviceFunction]
    private static int ReadAfterSetNullable(in int value, ref int? variable)
    {
        variable = 9;
        return value * 10 + variable.GetValueOrDefault();
    }

    [GpuDeviceFunction]
    private static int ReadAfterSet(in int value, ref int variable)
    {
        variable = 9;
        return value * 10 + variable;
    }

    // The value of q is copied before the callee writes q
    [GpuDeviceFunction]
    private static int GetValueOrDefaultAliasesValue(int x)
    {
        int? q = x;
        int d = 3;
        return ReadAfterSetNullable(q.GetValueOrDefault(d), ref q);
    }

    [GpuKernel]
    public static void GetValueOrDefaultAliasesValueKernel(int[] o, int x) => o[0] = GetValueOrDefaultAliasesValue(x);

    // q is null at run time, so the fallback d is copied before the callee writes d
    [GpuDeviceFunction]
    private static int GetValueOrDefaultAliasesFallback(int x)
    {
        int? q = null;
        if (x > 100)
        {
            q = x;
        }

        int d = x;
        return ReadAfterSet(q.GetValueOrDefault(d), ref d);
    }

    [GpuKernel]
    public static void GetValueOrDefaultAliasesFallbackKernel(int[] o, int x) =>
        o[0] = GetValueOrDefaultAliasesFallback(x);

    // --- An operator macro whose result is passed by value: h = x & y is JoinCells(h, x, y), so h is read first ---

    /// <summary>The target of <see cref="CellHandle"/>'s <c>&amp;</c>: writes through the handle it is given.</summary>
    [GpuDeviceFunction]
    public static unsafe void JoinCells(CellHandle result, CellHandle left, CellHandle right) =>
        *result.Cell = *left.Cell * 10 + *right.Cell;

    // Points h at to and returns a handle of r
    [GpuDeviceFunction]
    internal static unsafe CellHandle Redirect(ref CellHandle h, int* to, int* r)
    {
        h = new CellHandle(to);
        return new CellHandle(r);
    }

    // Points the element 0 of h at to and returns a handle of r
    [GpuDeviceFunction]
    internal static unsafe CellHandle RedirectElement(CellHandle[] h, int* to, int* r)
    {
        h[0] = new CellHandle(to);
        return new CellHandle(r);
    }

    // &: the right operand points h at m[1] after h was read; the result goes to m[0]
    [GpuKernel]
    public static unsafe void ByValueResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle(m);
        h = x & Redirect(ref h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // & with an element of an array as the target
    [GpuKernel]
    public static unsafe void ByValueElementResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        h[0] = x & RedirectElement(h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // & whose two operands both point h at m[1]: the left one is evaluated into a temporary before the call, and
    // the result h[0] was read before both
    [GpuKernel]
    public static unsafe void ByValueElementBothOperandsRedirectKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        h[0] = RedirectElement(h, m + 1, m + 2) & RedirectElement(h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // & with a field of a local as the target
    [GpuKernel]
    public static unsafe void ByValueFieldResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var s = new CellHolder { Handle = new CellHandle(m) };
        s.Handle = x & Redirect(ref s.Handle, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // &&: the right operand points h at m[1] after h was read; T.false(3) is false, so T.&(x, y) runs as with &
    [GpuKernel]
    public static unsafe void AndByValueResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle(m);
        h = x && Redirect(ref h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // && with an element of an array as the target
    [GpuKernel]
    public static unsafe void AndByValueElementResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        h[0] = x && RedirectElement(h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // && with a field of a local as the target
    [GpuKernel]
    public static unsafe void AndByValueFieldResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var s = new CellHolder { Handle = new CellHandle(m) };
        s.Handle = x && Redirect(ref s.Handle, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // ||: the right operand points h at m[1] after h was read; T.true(3) is false, so T.|(x, y) runs
    [GpuKernel]
    public static unsafe void OrByValueResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle(m);
        h = x || Redirect(ref h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // || with an element of an array as the target
    [GpuKernel]
    public static unsafe void OrByValueElementResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        h[0] = x || RedirectElement(h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // || with a field of a local as the target
    [GpuKernel]
    public static unsafe void OrByValueFieldResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var s = new CellHolder { Handle = new CellHandle(m) };
        s.Handle = x || Redirect(ref s.Handle, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // A result passed by value is read first, so the element h[1] outside the array throws before 100 / y does
    [GpuKernel]
    public static unsafe void ByValueElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = x & new CellHandle(m + 3 + 0 * (100 / y));
        o[0] = m[0];
        o[1] = m[1];
    }

    // The result h[1] outside the array is read before the left operand, which divides by y
    [GpuKernel]
    public static unsafe void LeftThrowsByValueElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = new CellHandle(m + 2 + 0 * (100 / y)) & new CellHandle(m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // && reads the result h[1] only after the left operand and its test, so 100 / y throws first
    [GpuKernel]
    public static unsafe void AndLeftThrowsByValueElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = new CellHandle(m + 2 + 0 * (100 / y)) && new CellHandle(m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // || reads the result h[1] only after the left operand and its test, so 100 / y throws first
    [GpuKernel]
    public static unsafe void OrLeftThrowsByValueElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = new CellHandle(m + 2 + 0 * (100 / y)) || new CellHandle(m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // && whose right operand is an operator macro of its own, which points h at m[1]: h was read before it
    [GpuKernel]
    public static unsafe void AndByValueResultNestedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle(m);
        h = x && (x + Redirect(ref h, m + 1, m + 3));
        o[0] = m[0];
        o[1] = m[1];
    }

    // The same with an element of an array
    [GpuKernel]
    public static unsafe void AndByValueElementResultNestedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        h[0] = x && (x + RedirectElement(h, m + 1, m + 3));
        o[0] = m[0];
        o[1] = m[1];
    }

    // || with an element of an array
    [GpuKernel]
    public static unsafe void OrByValueElementResultNestedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        h[0] = x || (x + RedirectElement(h, m + 1, m + 3));
        o[0] = m[0];
        o[1] = m[1];
    }

    // & with an operator macro on the right, which is computed before the call: h[0] is read before it
    [GpuKernel]
    public static unsafe void ByValueElementResultNestedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        h[0] = x & (x + RedirectElement(h, m + 1, m + 3));
        o[0] = m[0];
        o[1] = m[1];
    }

    // && over an operator macro on the right: the result h[1] outside the array is read before 100 / y
    [GpuKernel]
    public static unsafe void AndNestedByValueElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new CellHandle[1];
        h[0] = new CellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = x && (x + new CellHandle(m + 3 + 0 * (100 / y)));
        o[0] = m[0];
        o[1] = m[1];
    }

    // --- An operator macro whose result is passed as in: JoinInCells(in h[0], x, y) sees the handle that y stores ---

    /// <summary>The target of <see cref="InCellHandle"/>'s <c>&amp;</c>: writes through the location it is given.</summary>
    [GpuDeviceFunction]
    public static unsafe void JoinInCells(in InCellHandle result, InCellHandle left, InCellHandle right) =>
        *result.Cell = *left.Cell * 10 + *right.Cell;

    // Points the element 0 of h at to and returns a handle of r
    [GpuDeviceFunction]
    internal static unsafe InCellHandle RedirectInElement(InCellHandle[] h, int* to, int* r)
    {
        h[0] = new InCellHandle(to);
        return new InCellHandle(r);
    }

    // &: the location of h[0] is passed, so the result goes to m[1], where the right operand points h[0]
    [GpuKernel]
    public static unsafe void InElementResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        h[0] = x & RedirectInElement(h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // &&: the location of h[0] is passed, so the result goes to m[1], where the right operand points h[0]
    [GpuKernel]
    public static unsafe void AndInElementResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        h[0] = x && RedirectInElement(h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // ||: the location of h[0] is passed, so the result goes to m[1], where the right operand points h[0]
    [GpuKernel]
    public static unsafe void OrInElementResultRedirectedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        h[0] = x || RedirectInElement(h, m + 1, m + 3);
        o[0] = m[0];
        o[1] = m[1];
    }

    // & whose right operand is an operator macro of its own, computed before the call that is given the location of h[0]
    [GpuKernel]
    public static unsafe void InElementResultNestedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        h[0] = x & (x + RedirectInElement(h, m + 1, m + 3));
        o[0] = m[0];
        o[1] = m[1];
    }

    // && whose right operand is an operator macro of its own, which stores the handle of m[1] in h[0]
    [GpuKernel]
    public static unsafe void AndInElementResultNestedKernel(int[] o)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        h[0] = x && (x + RedirectInElement(h, m + 1, m + 3));
        o[0] = m[0];
        o[1] = m[1];
    }

    // A result passed as in is located first, so the element h[1] outside the array throws before 100 / y does
    [GpuKernel]
    public static unsafe void InElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = x & new InCellHandle(m + 3 + 0 * (100 / y));
        o[0] = m[0];
        o[1] = m[1];
    }

    // The same with &&, whose left operand is evaluated and tested first
    [GpuKernel]
    public static unsafe void AndInElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = x && new InCellHandle(m + 3 + 0 * (100 / y));
        o[0] = m[0];
        o[1] = m[1];
    }

    // The same with an operator macro on the right
    [GpuKernel]
    public static unsafe void AndNestedInElementOutsideKernel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        FillCells(m);
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[1];
        h[0] = new InCellHandle(m);
        int i = y == 0 ? 1 : 0;
        h[i] = x && (x + new InCellHandle(m + 3 + 0 * (100 / y)));
        o[0] = m[0];
        o[1] = m[1];
    }

    // The target of CellHandle's +: gives back right
    [GpuDeviceFunction]
    public static void SecondCell(ref CellHandle result, CellHandle left, CellHandle right) => result = right;

    // The target of InCellHandle's +: gives back right
    [GpuDeviceFunction]
    public static void SecondInCell(ref InCellHandle result, InCellHandle left, InCellHandle right) => result = right;

    // m[0] = 0, m[1] = 0, m[2] = 3, m[3] = 7
    [GpuDeviceFunction]
    internal static unsafe void FillCells(int* m)
    {
        m[0] = 0;
        m[1] = 0;
        m[2] = 3;
        m[3] = 7;
    }
}

/// <summary>
/// A handle of one <see cref="int"/> cell, whose <c>&amp;</c> and <c>|</c> write through the result they are given.
/// </summary>
public unsafe struct CellHandle
{
    public int* Cell;

    public CellHandle(int* cell) => Cell = cell;

    [GpuOperatorMacro(typeof(EvaluationOrderPendingBugsDifferentialKernels),
        nameof(EvaluationOrderPendingBugsDifferentialKernels.JoinCells))]
    public static CellHandle operator &(CellHandle left, CellHandle right) => throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(EvaluationOrderPendingBugsDifferentialKernels),
        nameof(EvaluationOrderPendingBugsDifferentialKernels.JoinCells))]
    public static CellHandle operator |(CellHandle left, CellHandle right) => throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(EvaluationOrderPendingBugsDifferentialKernels),
        nameof(EvaluationOrderPendingBugsDifferentialKernels.SecondCell))]
    public static CellHandle operator +(CellHandle left, CellHandle right) => throw new GpuOnlyException();

    public static bool operator true(CellHandle value) => *value.Cell > 100;

    public static bool operator false(CellHandle value) => *value.Cell < 0;
}

/// <summary>
/// A handle of one <see cref="int"/> cell, whose <c>&amp;</c> and <c>|</c> take their result as <see langword="in"/>.
/// </summary>
public unsafe struct InCellHandle
{
    public int* Cell;

    public InCellHandle(int* cell) => Cell = cell;

    [GpuOperatorMacro(typeof(EvaluationOrderPendingBugsDifferentialKernels),
        nameof(EvaluationOrderPendingBugsDifferentialKernels.JoinInCells))]
    public static InCellHandle operator &(InCellHandle left, InCellHandle right) => throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(EvaluationOrderPendingBugsDifferentialKernels),
        nameof(EvaluationOrderPendingBugsDifferentialKernels.JoinInCells))]
    public static InCellHandle operator |(InCellHandle left, InCellHandle right) => throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(EvaluationOrderPendingBugsDifferentialKernels),
        nameof(EvaluationOrderPendingBugsDifferentialKernels.SecondInCell))]
    public static InCellHandle operator +(InCellHandle left, InCellHandle right) => throw new GpuOnlyException();

    public static bool operator true(InCellHandle value) => *value.Cell > 100;

    public static bool operator false(InCellHandle value) => *value.Cell < 0;
}

/// <summary>A struct whose field receives the result of <see cref="CellHandle"/>'s operators.</summary>
public struct CellHolder
{
    public CellHandle Handle;
}
