#nullable enable
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.Shared.Syntax;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Forms of the order of evaluation that differ from C# on main, each listed in <c>KnownDivergences.yaml</c> under its
/// issue: #2822 (an array element assigned from <c>&amp;&amp;</c> or <c>||</c> over operator macros is checked before
/// the operands, so their exception or writes are lost), #2783 (when two call arguments each check, the native CPU
/// path can throw the later argument's exception first), #3044 (a deconstruction with a split in a later target is
/// evaluated out of C# order on the state machine of the CPU paths), #3134 (a tuple local that a later element of the
/// same deconstruction assigns is read after it on a managed stack). The kernels of #2978
/// (<c>q.GetValueOrDefault(d)</c> passed to an <c>in</c> parameter aliases <c>q</c> or <c>d</c> on the native CPU and
/// CUDA paths) stay as regression cases of that fixed form. Each device function holds one form and each kernel calls
/// it once on one thread; the kernels with a split hold their form themselves and run on a block of 32 threads.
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

    // --- A split in a later target of a deconstruction: C# selects the first target before it ---

    // Writes 1 to the log and returns the variable
    [GpuDeviceFunction]
    private static ref int SelectSlot(ref int slot, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref slot;
    }

    // Writes 2 to the log after a barrier
    [GpuDeviceFunction]
    private static int LogAfterBarrier(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 2;
        return 7;
    }

    // SelectSlot (1) runs before LogAfterBarrier (2). The model is named, so the case is the same in the build whose
    // kernels run on stacks, where C# order holds (SplitOperandOrderStackDifferentialKernels)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void RefCallBeforeLaterTargetSplitKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int slot = 0;
        (SelectSlot(ref slot, log, t), result[t + LogAfterBarrier(log, t) - 7]) = (3, 2);
        result[t] += slot * 10;
    }

    // The index of the second target rebinds its array after C# has read it, so result[t] gets the 5
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void IndexWritesArrayAfterRefCallTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int slot = 0;
        int[] b = result;
        (SelectSlot(ref slot, log, t), b[t + Warp.ShuffleSync(0xFFFFFFFFu, (b = log)[t] * 0, t)]) = (3, 5);
        result[t] += slot * 10;
    }

    // --- A tuple local that a later element of the same deconstruction assigns ---

    // The elements are evaluated from left to right, so x and y are the 4 and the 5. A stack kernel that does not read
    // the mask takes u apart after the split on the managed path. A build without stacks has no such kernel; the case
    // stays defined there and its test does not run
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    [GpuKernel(CpuExecutionModel.Stack)]
#else
    [GpuKernel]
#endif
    public static void NestedTargetsOfATupleLocalOnStacksKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        (int, int) u = (4, 5);
        ((x, y), z) = (u, Warp.ShuffleSync(0xFFFFFFFFu, (u = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z;
    }
}
