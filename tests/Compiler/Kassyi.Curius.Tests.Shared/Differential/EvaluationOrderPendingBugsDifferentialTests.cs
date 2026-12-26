#nullable enable
using System;
using Kassyi.Curius.Tests.Shared.Syntax;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.EvaluationOrderPendingBugsDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Forms of the order of evaluation that differ from C# on main, on the managed, native and CUDA paths. The cells that
/// still differ are listed in <c>KnownDivergences.yaml</c> under their issue; the rest of each case is compared, and a
/// listed cell that starts to match fails the test so that its entry is removed. The operator macros of
/// <see cref="TruthValue"/> have no C# body, so the cases over them use a model that writes out the C# definition of
/// <c>&amp;&amp;</c> and <c>||</c>, and the cases with a split state the C# result of one thread; the other cases use
/// the C# of the kernel.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class EvaluationOrderPendingBugsDifferentialTests
{
    // C#: a null array with y = 0 throws the DivideByZeroException of the right operand, with y = 4
    // NullReferenceException at the store; with an array, T.false(1) is false and T.&(1, 25) = 1 * 10 + 25 = 35
    internal static readonly DifferentialCase s_andRightThrows = CreateMacro(
        nameof(K.AndRightThrowsKernel),
        inputs: static seed => seed switch
        {
            0 => Truths(null).InScalar("y", 0),
            1 => Truths(new TruthValue[1]).InScalar("y", 4),
            _ => Truths(null).InScalar("y", 4),
        },
        launch: static (b, s) => K.LaunchAndRightThrowsKernel(
            b.Get<int>("o"), b.GetNullable<TruthValue>("a"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        model: AndRightThrowsModel,
        seeds: [0, 1, 2],
        thrown: static seed => seed switch
        {
            0 => Throws<DivideByZeroException>(),
            2 => Throws<NullReferenceException>(),
            _ => null,
        });

    // C#: as && with ||: T.true(0) is false, so the right operand runs: T.|(0, 25) = 0 * 100 + 25 = 25
    internal static readonly DifferentialCase s_orRightThrows = CreateMacro(
        nameof(K.OrRightThrowsKernel),
        inputs: static seed => seed switch
        {
            0 => Truths(null).InScalar("y", 0),
            1 => Truths(new TruthValue[1]).InScalar("y", 4),
            _ => Truths(null).InScalar("y", 4),
        },
        launch: static (b, s) => K.LaunchOrRightThrowsKernel(
            b.Get<int>("o"), b.GetNullable<TruthValue>("a"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        model: OrRightThrowsModel,
        seeds: [0, 1, 2],
        thrown: static seed => seed switch
        {
            0 => Throws<DivideByZeroException>(),
            2 => Throws<NullReferenceException>(),
            _ => null,
        });

    // C#: CountLeft makes o = { 100 } before the store: a null array throws NullReferenceException with o = { 100 };
    // with an array, T.&(1, 1) = 11
    internal static readonly DifferentialCase s_andLeftWrites = CreateMacro(
        nameof(K.AndLeftWritesKernel),
        inputs: static seed => Truths(seed == 0 ? null : new TruthValue[1]),
        launch: static (b, s) => K.LaunchAndLeftWritesKernel(
            b.Get<int>("o"), b.GetNullable<TruthValue>("a"), gridDimX: s.GridX, blockDimX: s.BlockX),
        model: AndLeftWritesModel,
        seeds: [0, 1],
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null);

    // C#: Count makes o = { 1 } before the store: a null array throws NullReferenceException with o = { 1 }; with an
    // array, T.&(1, 1) = 11
    internal static readonly DifferentialCase s_andRightWrites = CreateMacro(
        nameof(K.AndRightWritesKernel),
        inputs: static seed => Truths(seed == 0 ? null : new TruthValue[1]),
        launch: static (b, s) => K.LaunchAndRightWritesKernel(
            b.Get<int>("o"), b.GetNullable<TruthValue>("a"), gridDimX: s.GridX, blockDimX: s.BlockX),
        model: AndRightWritesModel,
        seeds: [0, 1],
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null);

    // C#: CountLeft makes o = { 100 } and T.true(1) holds, so the right operand does not run: a null array throws
    // NullReferenceException with o = { 100 }; with an array, the result is the left operand, 1
    internal static readonly DifferentialCase s_orLeftWrites = CreateMacro(
        nameof(K.OrLeftWritesKernel),
        inputs: static seed => Truths(seed == 0 ? null : new TruthValue[1]),
        launch: static (b, s) => K.LaunchOrLeftWritesKernel(
            b.Get<int>("o"), b.GetNullable<TruthValue>("a"), gridDimX: s.GridX, blockDimX: s.BlockX),
        model: OrLeftWritesModel,
        seeds: [0, 1],
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null);

    // C#: T.true(0) is false, so Count runs and makes o = { 1 }: a null array throws NullReferenceException with
    // o = { 1 }; with an array, T.|(0, 1) = 0 * 100 + 1 = 1
    internal static readonly DifferentialCase s_orRightWrites = CreateMacro(
        nameof(K.OrRightWritesKernel),
        inputs: static seed => Truths(seed == 0 ? null : new TruthValue[1]),
        launch: static (b, s) => K.LaunchOrRightWritesKernel(
            b.Get<int>("o"), b.GetNullable<TruthValue>("a"), gridDimX: s.GridX, blockDimX: s.BlockX),
        model: OrRightWritesModel,
        seeds: [0, 1],
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null);

    // C#: a[i] is evaluated before 100 / y: a null array throws NullReferenceException whether y is 0 or 4; with an
    // array and y = 0 the division throws DivideByZeroException; 7 * 10 + 100 / 4 = 95
    internal static readonly DifferentialCase s_callNullDivide = Create(
        nameof(K.CallNullDivideKernel),
        inputs: Elements,
        launch: static (b, s) => K.LaunchCallNullDivideKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: NullFirst);

    // C#: the same with the conversion of w, which divides 100 by y
    internal static readonly DifferentialCase s_callNullConversion = Create(
        nameof(K.CallNullConversionKernel),
        inputs: Elements,
        launch: static (b, s) => K.LaunchCallNullConversionKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: NullFirst);

    // C#: 100 / y is evaluated before a[i]: y = 0 throws DivideByZeroException with or without an array, a null array
    // with y = 4 NullReferenceException; 100 / 4 * 10 + 7 = 257
    internal static readonly DifferentialCase s_callDivideNull = Create(
        nameof(K.CallDivideNullKernel),
        inputs: Elements,
        launch: static (b, s) => K.LaunchCallDivideNullKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 or 3 => Throws<DivideByZeroException>(),
            2 => Throws<NullReferenceException>(),
            _ => null,
        });

    // C#: the in parameter gets a copy of q's value (5), the callee sets q to 9: 5 * 10 + 9 = 59 (99 if it named q);
    // x = 0: 9
    internal static readonly DifferentialCase s_getValueOrDefaultAliasesValue = Create(
        nameof(K.GetValueOrDefaultAliasesValueKernel),
        inputs: static seed => Result().InScalar("x", seed == 0 ? 5 : 0),
        launch: static (b, s) => K.LaunchGetValueOrDefaultAliasesValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX),
        seeds: [0, 1]);

    // C#: q is null, so the in parameter gets a copy of d (5), the callee sets d to 9: 5 * 10 + 9 = 59 (99 if it named
    // d); x = 0: 9
    internal static readonly DifferentialCase s_getValueOrDefaultAliasesFallback = Create(
        nameof(K.GetValueOrDefaultAliasesFallbackKernel),
        inputs: static seed => Result().InScalar("x", seed == 0 ? 5 : 0),
        launch: static (b, s) => K.LaunchGetValueOrDefaultAliasesFallbackKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX),
        seeds: [0, 1]);

    // C#: SelectSlot makes the log 1, then LogAfterBarrier 12; result = 2 + 3 * 10 = 32
    internal static readonly DifferentialCase s_refCallBeforeLaterTargetSplit = CreateSplit(
        nameof(K.RefCallBeforeLaterTargetSplitKernel),
        launch: static (b, s) => K.LaunchRefCallBeforeLaterTargetSplitKernel(
            b.Get<int>("log"), b.Get<int>("result"), gridDimX: s.GridX, blockDimX: s.BlockX),
        log: 12,
        result: 32);

    // C#: SelectSlot makes the log 1; the store goes to the array read before the split: result = 5 + 3 * 10 = 35
    internal static readonly DifferentialCase s_indexWritesArrayAfterRefCallTarget = CreateSplit(
        nameof(K.IndexWritesArrayAfterRefCallTargetKernel),
        launch: static (b, s) => K.LaunchIndexWritesArrayAfterRefCallTargetKernel(
            b.Get<int>("log"), b.Get<int>("result"), gridDimX: s.GridX, blockDimX: s.BlockX),
        log: 1,
        result: 35);

    // The C# standard, section 12.23.3, evaluates each element once from left to right: 4 * 100 + 5 * 10 + 6. The
    // .NET 10 compiler gives 676, so the expected value is written out
    internal static readonly DifferentialCase s_nestedTargetsOfATupleLocalOnStacks =
        new(DiffKernelNames.Of(typeof(K), nameof(K.NestedTargetsOfATupleLocalOnStacksKernel)))
        {
            Shape = LaunchShape.ForRows(32, blockX: 32),
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = static (b, s) => K.LaunchNestedTargetsOfATupleLocalOnStacksKernel(
                b.Get<int>("result"), gridDimX: s.GridX, blockDimX: s.BlockX),
            Reference = static (b, _) => b.Get<int>("result").AsSpan().Fill(456),
        };

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost): the entry in KnownDivergences.yaml lists the cells that still differ; #2981 (IR:
    // operator macros, with their C++ and managed writers) is the issue whose work fixes it
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroAnd_RightOperandThrowsIntoNullArray_ThrowsTheOperandException() =>
        DifferentialRunner.Run(s_andRightThrows);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost): the entry in KnownDivergences.yaml lists the cells that still differ; #2981 (IR:
    // operator macros, with their C++ and managed writers) is the issue whose work fixes it
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOr_RightOperandThrowsIntoNullArray_ThrowsTheOperandException() =>
        DifferentialRunner.Run(s_orRightThrows);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost): the entry in KnownDivergences.yaml lists the cells that still differ; #2981 (IR:
    // operator macros, with their C++ and managed writers) is the issue whose work fixes it
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroAnd_LeftOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_andLeftWrites);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost): the entry in KnownDivergences.yaml lists the cells that still differ; #2981 (IR:
    // operator macros, with their C++ and managed writers) is the issue whose work fixes it
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroAnd_RightOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_andRightWrites);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost): the entry in KnownDivergences.yaml lists the cells that still differ; #2981 (IR:
    // operator macros, with their C++ and managed writers) is the issue whose work fixes it
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOr_LeftOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_orLeftWrites);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost): the entry in KnownDivergences.yaml lists the cells that still differ; #2981 (IR:
    // operator macros, with their C++ and managed writers) is the issue whose work fixes it
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOr_RightOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_orRightWrites);

    // #2783 (when two call arguments each check, the native CPU path can throw the later argument's exception first):
    // the entry in KnownDivergences.yaml lists the cells that still differ
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Call_NullElementThenZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_callNullDivide);

    // #2783 (when two call arguments each check, the native CPU path can throw the later argument's exception first):
    // the entry in KnownDivergences.yaml lists the cells that still differ
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Call_NullElementThenThrowingConversion_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_callNullConversion);

    // #2783 (when two call arguments each check, the native CPU path can throw the later argument's exception first):
    // the entry in KnownDivergences.yaml lists the cells that still differ
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Call_ZeroDivisorThenNullElement_ThrowsDivideByZeroFirst() =>
        DifferentialRunner.Run(s_callDivideNull);

    // #2978 (q.GetValueOrDefault(d) passed to an in parameter aliases q or d on the native CPU and CUDA paths): every
    // path now passes a copy, so the case has no entry in KnownDivergences.yaml
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void GetValueOrDefault_ValuePassedByInAndWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_getValueOrDefaultAliasesValue);

    // #2978 (q.GetValueOrDefault(d) passed to an in parameter aliases q or d on the native CPU and CUDA paths): every
    // path now passes a copy, so the case has no entry in KnownDivergences.yaml
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void GetValueOrDefault_FallbackPassedByInAndWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_getValueOrDefaultAliasesFallback);

    // #3044 (a deconstruction with a split in a conditional value, a later target or a later value is evaluated out of
    // C# order on the CPU paths): the entry in KnownDivergences.yaml lists the cells that still differ
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Deconstruction_SplitInLaterTargetAfterRefCall_SelectsTheFirstTargetFirst() =>
        DifferentialRunner.Run(s_refCallBeforeLaterTargetSplit);

    // #3044 (a deconstruction with a split in a conditional value, a later target or a later value is evaluated out of
    // C# order on the CPU paths): the entry in KnownDivergences.yaml lists the cells that still differ
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Deconstruction_LaterIndexRebindsItsArray_StoresIntoTheArrayReadFirst() =>
        DifferentialRunner.Run(s_indexWritesArrayAfterRefCallTarget);

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    // #3134 (The CPU paths disagree on a tuple local that a later element of the same deconstruction reassigns): the
    // entry in KnownDivergences.yaml lists the cells that still differ
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Deconstruction_LaterElementAssignsATupleLocalOnStacks_ReadsTheTupleFirst() =>
        DifferentialRunner.Run(s_nestedTargetsOfATupleLocalOnStacks);
#endif

    // C#: T.false(1) is false, so 100 / y runs and T.&(1, 100 / y) is stored last, which checks a
    private static void AndRightThrowsModel(DiffBuffers b, LaunchShape _)
    {
        TruthValue[]? a = b.GetNullable<TruthValue>("a");
        int y = b.GetScalar<int>("y");
        var left = new TruthValue(1);
        var result = left.Value < 0 ? left : new TruthValue(left.Value * 10 + 100 / y);
#pragma warning disable CS8602 // C#: the store into a null array throws NullReferenceException after both operands
        a[0] = result;
#pragma warning restore CS8602
    }

    // C#: T.true(0) is false, so 100 / y runs and T.|(0, 100 / y) is stored last, which checks a
    private static void OrRightThrowsModel(DiffBuffers b, LaunchShape _)
    {
        TruthValue[]? a = b.GetNullable<TruthValue>("a");
        int y = b.GetScalar<int>("y");
        var left = new TruthValue(0);
        var result = left.Value > 0 ? left : new TruthValue(left.Value * 100 + 100 / y);
#pragma warning disable CS8602 // C#: the store into a null array throws NullReferenceException after both operands
        a[0] = result;
#pragma warning restore CS8602
    }

    // C#: CountLeft runs (o[0] += 100), T.false(1) is false so T.&(1, 1) = 11 runs, then the store checks a
    private static void AndLeftWritesModel(DiffBuffers b, LaunchShape _)
    {
        int[] o = b.Get<int>("o");
        TruthValue[]? a = b.GetNullable<TruthValue>("a");
        o[0] += 100;
        var left = new TruthValue(1);
        var result = left.Value < 0 ? left : new TruthValue(left.Value * 10 + 1);
#pragma warning disable CS8602 // C#: the store into a null array throws NullReferenceException after both operands
        a[0] = result;
#pragma warning restore CS8602
    }

    // C#: T.false(1) is false, so Count runs (o[0] += 1) and T.&(1, 1) = 11, then the store checks a
    private static void AndRightWritesModel(DiffBuffers b, LaunchShape _)
    {
        int[] o = b.Get<int>("o");
        TruthValue[]? a = b.GetNullable<TruthValue>("a");
        var left = new TruthValue(1);
        TruthValue result = left;
        if (left.Value >= 0)
        {
            o[0] += 1;
            result = new TruthValue(left.Value * 10 + 1);
        }

#pragma warning disable CS8602 // C#: the store into a null array throws NullReferenceException after both operands
        a[0] = result;
#pragma warning restore CS8602
    }

    // C#: CountLeft runs (o[0] += 100), T.true(1) holds so the right operand does not run, then the store checks a
    private static void OrLeftWritesModel(DiffBuffers b, LaunchShape _)
    {
        int[] o = b.Get<int>("o");
        TruthValue[]? a = b.GetNullable<TruthValue>("a");
        o[0] += 100;
        var left = new TruthValue(1);
        var result = left.Value > 0 ? left : new TruthValue(left.Value * 100 + 1);
#pragma warning disable CS8602 // C#: the store into a null array throws NullReferenceException after the operand
        a[0] = result;
#pragma warning restore CS8602
    }

    // C#: T.true(0) is false, so Count runs (o[0] += 1) and T.|(0, 1) = 1, then the store checks a
    private static void OrRightWritesModel(DiffBuffers b, LaunchShape _)
    {
        int[] o = b.Get<int>("o");
        TruthValue[]? a = b.GetNullable<TruthValue>("a");
        var left = new TruthValue(0);
        TruthValue result = left;
        if (left.Value <= 0)
        {
            o[0] += 1;
            result = new TruthValue(left.Value * 100 + 1);
        }

#pragma warning disable CS8602 // C#: the store into a null array throws NullReferenceException after both operands
        a[0] = result;
#pragma warning restore CS8602
    }

    // The buffer o the kernels write, and the array a, null or one default element
    private static DiffBuffers Truths(TruthValue[]? a) => new DiffBuffers()
        .In("o", new[] { 0 }, OutputPolicy.Exact)
        .InNullable("a", a, a is null ? null : OutputPolicy.Exact, readOnly: a is null);

    // The seeds of the calls with two checking arguments: (a, i, y) = (null, 0, 0), ({ 7 }, 0, 4), (null, 0, 4),
    // ({ 7 }, 0, 0)
    private static DiffBuffers Elements(int seed) => seed switch
    {
        0 => Result().InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 0),
        1 => Result().InNullable("a", new[] { 7 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 4),
        2 => Result().InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 4),
        _ => Result().InNullable("a", new[] { 7 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 0),
    };

    private static ExceptionPolicy? NullFirst(int seed) => seed switch
    {
        0 or 2 => Throws<NullReferenceException>(),
        3 => Throws<DivideByZeroException>(),
        _ => null,
    };

    private static DiffBuffers Result() => new DiffBuffers().Out<int>("o", 1, OutputPolicy.Exact);

    private static ExceptionPolicy Throws<TException>()
        where TException : Exception =>
        new(typeof(TException), DiffPaths.CheckedPaths());

    // One thread over a kernel with operator macros, whose oracle is the model of its C#
    private static DifferentialCase CreateMacro(
        string kernel,
        Func<int, DiffBuffers> inputs,
        Action<DiffBuffers, LaunchShape> launch,
        Action<DiffBuffers, LaunchShape> model,
        Func<int, ExceptionPolicy?> thrown,
        int[] seeds) =>
        new(DiffKernelNames.Of(typeof(K), kernel))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = seeds,
            Inputs = (rng, _) => inputs(rng.Seed),
            Launch = launch,
            Oracle = model,
            ExpectedException = (rng, _) => thrown(rng.Seed),
        };

    // One warp over a kernel with a split, whose oracle is the C# result of each thread
    private static DifferentialCase CreateSplit(
        string kernel,
        Action<DiffBuffers, LaunchShape> launch,
        int log,
        int result) =>
        new(DiffKernelNames.Of(typeof(K), kernel))
        {
            Shape = LaunchShape.ForRows(32, blockX: 32),
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .Out<int>("log", shape.Rows, OutputPolicy.Exact)
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = launch,
            Reference = (b, _) =>
            {
                b.Get<int>("log").AsSpan().Fill(log);
                b.Get<int>("result").AsSpan().Fill(result);
            },
        };

    // One thread, the oracle is the C# of the kernel
    private static DifferentialCase Create(
        string kernel,
        Func<int, DiffBuffers> inputs,
        Action<DiffBuffers, LaunchShape> launch,
        Func<int, ExceptionPolicy?>? thrown = null,
        int[]? seeds = null) =>
        new(DiffKernelNames.Of(typeof(K), kernel))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = seeds ?? [0, 1, 2, 3],
            Inputs = (rng, _) => inputs(rng.Seed),
            Launch = launch,
            OracleIsLaunch = true,
            ExpectedException = thrown is null ? null : (rng, _) => thrown(rng.Seed),
        };
}
