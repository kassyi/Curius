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
}
