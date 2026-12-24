#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Tests.Shared.Syntax;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.EvaluationOrderPendingBugsDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Forms of the order of evaluation that once differed from C#, on the managed, native and CUDA paths. A cell that
/// differs again is listed in <c>KnownDivergences.yaml</c> under its issue; the rest of each case is compared, and a
/// listed cell that starts to match fails the test so that its entry is removed. The operator macros of
/// <see cref="TruthValue"/> have no C# body, so the cases over them use a model that writes out the C# definition of
/// <c>&amp;&amp;</c> and <c>||</c>; the other cases use the C# of the kernel.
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

    // C#: a wrapper around the array names the same array, so each case is s_andRightThrows again
    // (T.&(1, 25) = 35 for & as well)
    internal static readonly DifferentialCase[] s_wrappedTargets =
    [
        CreateWrappedTarget(nameof(K.ElementTargetKernel), K.LaunchElementTargetKernel),
        CreateWrappedTarget(nameof(K.ElementTargetOneCheckKernel), K.LaunchElementTargetOneCheckKernel),
        CreateWrappedTarget(nameof(K.CheckedArrayTargetKernel), K.LaunchCheckedArrayTargetKernel),
        CreateWrappedTarget(nameof(K.ForgivenArrayTargetKernel), K.LaunchForgivenArrayTargetKernel),
    ];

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

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroAnd_RightOperandThrowsIntoNullArray_ThrowsTheOperandException() =>
        DifferentialRunner.Run(s_andRightThrows);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOr_RightOperandThrowsIntoNullArray_ThrowsTheOperandException() =>
        DifferentialRunner.Run(s_orRightThrows);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroAnd_LeftOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_andLeftWrites);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroAnd_RightOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_andRightWrites);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOr_LeftOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_orLeftWrites);

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOr_RightOperandWritesIntoNullArray_KeepsTheWrite() =>
        DifferentialRunner.Run(s_orRightWrites);

    public static TheoryData<string> WrappedTargetNames => [.. s_wrappedTargets.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(WrappedTargetNames))]
    [Scenario(TestScenario.SadPath)]
    public void Macro_TargetInWrapper_ThrowsTheOperandExceptionBeforeTheStore(string caseName) =>
        DifferentialRunner.Run(s_wrappedTargets.Single(c => c.Name == caseName));

    // #2783 (when two call arguments each check, the native CPU path can throw the later argument's exception first):
    // every path now keeps the C# order, so the case has no entry in KnownDivergences.yaml
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Call_NullElementThenZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_callNullDivide);

    // #2783 (when two call arguments each check, the native CPU path can throw the later argument's exception first):
    // every path now keeps the C# order, so the case has no entry in KnownDivergences.yaml
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Call_NullElementThenThrowingConversion_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_callNullConversion);

    // #2783 (when two call arguments each check, the native CPU path can throw the later argument's exception first):
    // every path now keeps the C# order, so the case has no entry in KnownDivergences.yaml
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

    // A kernel that stores T(1) & T(100 / y) (or &&) into the first element of a
    private static DifferentialCase CreateWrappedTarget(string kernel, DiffLaunch<int[], TruthValue[]?, int> launch) =>
        CreateMacro(
            kernel,
            inputs: static seed => Truths(seed == 1 ? new TruthValue[1] : null).InScalar("y", seed == 0 ? 0 : 4),
            launch: (b, s) => launch(
                b.Get<int>("o"), b.GetNullable<TruthValue>("a"), b.GetScalar<int>("y"),
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            model: AndRightThrowsModel,
            seeds: [0, 1, 2],
            thrown: static seed => seed switch
            {
                0 => Throws<DivideByZeroException>(),
                2 => Throws<NullReferenceException>(),
                _ => null,
            });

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
