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
public unsafe class EvaluationOrderPendingBugsDifferentialTests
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

    // C#: with y = 0 the index 2 is outside the array, but 100 / y throws DivideByZeroException first; with y = 4 the
    // element 1 receives T.&(1 + 4, 25) = 5 * 10 + 25 = 75 and i is 2 (for && as well: T.false(5) is false)
    internal static readonly DifferentialCase[] s_elementIndexWritten =
    [
        CreateIndexWritten(nameof(K.ElementIndexWrittenKernel), K.LaunchElementIndexWrittenKernel),
        CreateIndexWritten(nameof(K.ElementIndexWrittenAndKernel), K.LaunchElementIndexWrittenAndKernel),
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

    // #2822 (an array element assigned from && or || over operator macros is checked before the operands, so their
    // exception or writes are lost)
    [SkippableTheory]
    [MemberData(nameof(IndexWrittenNames))]
    [Scenario(TestScenario.SadPath)]
    public void Macro_OperandWritesTheIndexOfTheTarget_ThrowsTheOperandExceptionBeforeTheStore(string caseName) =>
        DifferentialRunner.Run(s_elementIndexWritten.Single(c => c.Name == caseName));

    public static TheoryData<string> IndexWrittenNames => [.. s_elementIndexWritten.Select(static c => c.Name)];

    public static TheoryData<string> WrappedTargetNames => [.. s_wrappedTargets.Select(static c => c.Name)];

    // C#: h = x & y calls JoinCells(h, x, y), and h = x && y and h = x || y are T.false(x) ? x : T.&(x, y) and
    // T.true(x) ? x : T.|(x, y): T.false(3) and T.true(3) are false, so each reads h before the right operand points it
    // at m[1], and JoinCells writes 3 * 10 + 7 = 37 into m[0] while m[1] stays 0
    internal static readonly DifferentialCase[] s_byValueResults =
    [
        CreateByValueResult(nameof(K.ByValueResultRedirectedKernel), K.LaunchByValueResultRedirectedKernel,
            static m => ByValueVariableModel(MacroForm.And, m)),
        CreateByValueResult(nameof(K.ByValueElementResultRedirectedKernel),
            K.LaunchByValueElementResultRedirectedKernel, static m => ByValueElementModel(MacroForm.And, m)),
        CreateByValueResult(nameof(K.ByValueFieldResultRedirectedKernel), K.LaunchByValueFieldResultRedirectedKernel,
            static m => ByValueFieldModel(MacroForm.And, m)),
        CreateByValueResult(nameof(K.AndByValueResultRedirectedKernel), K.LaunchAndByValueResultRedirectedKernel,
            static m => ByValueVariableModel(MacroForm.ConditionalAnd, m)),
        CreateByValueResult(nameof(K.ByValueElementBothOperandsRedirectKernel),
            K.LaunchByValueElementBothOperandsRedirectKernel, static m => ByValueElementBothOperandsModel(m)),
        CreateByValueResult(nameof(K.AndByValueElementResultRedirectedKernel),
            K.LaunchAndByValueElementResultRedirectedKernel, static m => ByValueElementModel(MacroForm.ConditionalAnd, m)),
        CreateByValueResult(nameof(K.AndByValueFieldResultRedirectedKernel),
            K.LaunchAndByValueFieldResultRedirectedKernel, static m => ByValueFieldModel(MacroForm.ConditionalAnd, m)),
        CreateByValueResult(nameof(K.OrByValueResultRedirectedKernel), K.LaunchOrByValueResultRedirectedKernel,
            static m => ByValueVariableModel(MacroForm.ConditionalOr, m)),
        CreateByValueResult(nameof(K.OrByValueElementResultRedirectedKernel),
            K.LaunchOrByValueElementResultRedirectedKernel, static m => ByValueElementModel(MacroForm.ConditionalOr, m)),
        CreateByValueResult(nameof(K.OrByValueFieldResultRedirectedKernel),
            K.LaunchOrByValueFieldResultRedirectedKernel, static m => ByValueFieldModel(MacroForm.ConditionalOr, m)),
        CreateByValueResult(nameof(K.AndByValueResultNestedKernel),
            K.LaunchAndByValueResultNestedKernel, static m => ByValueVariableModel(MacroForm.ConditionalAnd, m)),
        CreateByValueResult(nameof(K.ByValueElementResultNestedKernel),
            K.LaunchByValueElementResultNestedKernel, static m => ByValueElementModel(MacroForm.And, m)),
        CreateByValueResult(nameof(K.AndByValueElementResultNestedKernel),
            K.LaunchAndByValueElementResultNestedKernel, static m => ByValueElementModel(MacroForm.ConditionalAnd, m)),
        CreateByValueResult(nameof(K.OrByValueElementResultNestedKernel),
            K.LaunchOrByValueElementResultNestedKernel, static m => ByValueElementModel(MacroForm.ConditionalOr, m)),
    ];

    // C#: JoinInCells(in h[0], x, <right>) gets the location of h[0], so it writes through the handle that the right
    // operand has stored there
    internal static readonly DifferentialCase[] s_inResults =
    [
        CreateByValueResult(nameof(K.InElementResultRedirectedKernel),
            K.LaunchInElementResultRedirectedKernel, InElementModel),
        CreateByValueResult(nameof(K.AndInElementResultRedirectedKernel),
            K.LaunchAndInElementResultRedirectedKernel, InElementModel),
        CreateByValueResult(nameof(K.OrInElementResultRedirectedKernel),
            K.LaunchOrInElementResultRedirectedKernel, InElementModel),
        CreateByValueResult(nameof(K.InElementResultNestedKernel),
            K.LaunchInElementResultNestedKernel, InElementModel),
        CreateByValueResult(nameof(K.AndInElementResultNestedKernel),
            K.LaunchAndInElementResultNestedKernel, InElementModel),
    ];

    public static TheoryData<string> InResultNames => [.. s_inResults.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(InResultNames))]
    [Scenario(TestScenario.HappyPath)]
    public void Macro_RightOperandRedirectsAResultPassedAsIn_WritesThroughTheHandleStoredLast(string caseName) =>
        DifferentialRunner.Run(s_inResults.Single(c => c.Name == caseName));

    // C#: JoinCells(h[i], x, ..) reads h[i] first: with y = 0, i is 1 and IndexOutOfRangeException comes before the
    // DivideByZeroException of 100 / y; with y = 4 JoinCells writes 37 into m[0]. A release CUDA build does not check the
    // index (the semantics charter, section 3), so only a checked build is asked for the exception there
    internal static readonly DifferentialCase[] s_resultsOutside =
    [
        CreateResultOutside(nameof(K.ByValueElementOutsideKernel), K.LaunchByValueElementOutsideKernel),
        CreateResultOutside(nameof(K.AndNestedByValueElementOutsideKernel),
            K.LaunchAndNestedByValueElementOutsideKernel),
        CreateResultOutside(nameof(K.InElementOutsideKernel), K.LaunchInElementOutsideKernel),
        CreateResultOutside(nameof(K.AndInElementOutsideKernel), K.LaunchAndInElementOutsideKernel),
        CreateResultOutside(nameof(K.AndNestedInElementOutsideKernel),
            K.LaunchAndNestedInElementOutsideKernel),
    ];

    private static DifferentialCase CreateResultOutside(string kernel, DiffLaunch<int[], int> launch) => CreateMacro(
        kernel,
        inputs: static seed => new DiffBuffers()
            .In("o", new int[2], OutputPolicy.Exact)
            .InScalar("y", seed == 0 ? 0 : 4),
        launch: (b, s) => launch(
            b.Get<int>("o"), b.GetScalar<int>("y"),
            s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
        model: static (b, _) => ByValueElementOutsideModel(b.Get<int>("o"), b.GetScalar<int>("y")),
        seeds: [0, 1],
        thrown: static seed => seed == 0
            ? new ExceptionPolicy(typeof(IndexOutOfRangeException), DiffPaths.CheckedPaths(checkedBuildOnlyOnCuda: true))
            : null);

    public static TheoryData<string> ResultOutsideNames =>
        [.. s_resultsOutside.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(ResultOutsideNames))]
    [Scenario(TestScenario.SadPath)]
    public void Macro_ResultPassedByValueOrInOutsideTheArray_ThrowsBeforeTheOperands(string caseName) =>
        DifferentialRunner.Run(s_resultsOutside.Single(c => c.Name == caseName));

    // The left operand divides by y as well. C#: JoinCells(h[i], <left>, ..) reads h[i] before the left operand, so & throws
    // IndexOutOfRangeException (checked builds only on CUDA, as above); && and || read h[i] only in the call after the
    // left operand and its test, so they throw the DivideByZeroException of 100 / y on every path
    internal static readonly DifferentialCase[] s_leftThrowsByValueElementOutside =
    [
        CreateLeftThrowsByValueElementOutside(nameof(K.LeftThrowsByValueElementOutsideKernel),
            K.LaunchLeftThrowsByValueElementOutsideKernel, MacroForm.And),
        CreateLeftThrowsByValueElementOutside(nameof(K.AndLeftThrowsByValueElementOutsideKernel),
            K.LaunchAndLeftThrowsByValueElementOutsideKernel, MacroForm.ConditionalAnd),
        CreateLeftThrowsByValueElementOutside(nameof(K.OrLeftThrowsByValueElementOutsideKernel),
            K.LaunchOrLeftThrowsByValueElementOutsideKernel, MacroForm.ConditionalOr),
    ];

    public static TheoryData<string> LeftThrowsByValueElementOutsideNames =>
        [.. s_leftThrowsByValueElementOutside.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(LeftThrowsByValueElementOutsideNames))]
    [Scenario(TestScenario.SadPath)]
    public void Macro_LeftOperandThrowsBesideAResultOutsideTheArray_ThrowsInTheOrderOfTheExpansion(string caseName) =>
        DifferentialRunner.Run(s_leftThrowsByValueElementOutside.Single(c => c.Name == caseName));

    public static TheoryData<string> ByValueResultNames => [.. s_byValueResults.Select(static c => c.Name)];

    // #3279 (an operator macro that takes its result by value writes through the rebound handle on the native CPU
    // path when the right operand of && rebinds the target)
    [SkippableTheory]
    [MemberData(nameof(ByValueResultNames))]
    [Scenario(TestScenario.HappyPath)]
    public void Macro_RightOperandRedirectsAResultPassedByValue_WritesThroughTheHandleReadFirst(string caseName) =>
        DifferentialRunner.Run(s_byValueResults.Single(c => c.Name == caseName));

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

    // C#: the array and i are read, then i++ + y and 100 / y, and T.&(left, right) = left * 10 + right is stored
    // last, which checks the element
    private static void ElementIndexWrittenModel(DiffBuffers b, LaunchShape _)
    {
        int[] o = b.Get<int>("o");
        int y = b.GetScalar<int>("y");
        var sums = new TruthValue[2];
        int i = y == 0 ? 2 : 1;
        int index = i;
        var left = new TruthValue(i++ + y);
        var right = new TruthValue(100 / y);
        sums[index] = new TruthValue(left.Value * 10 + right.Value);
        o[0] = i * 100 + sums[1].Value;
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

    private enum MacroForm
    {
        And,
        ConditionalAnd,
        ConditionalOr,
    }

    private unsafe delegate void CellsModel(int* m);

    // A kernel that writes its two cells m[0] and m[1] into o, and the model that computes them
    private static DifferentialCase CreateByValueResult(string kernel, DiffLaunch<int[]> launch, CellsModel model) =>
        CreateMacro(
            kernel,
            inputs: static _ => new DiffBuffers().In("o", new int[2], OutputPolicy.Exact),
            launch: (b, s) => launch(
                b.Get<int>("o"), s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            model: (b, _) => RunCellsModel(b.Get<int>("o"), model),
            seeds: [0],
            thrown: static _ => null);

    private static unsafe void RunCellsModel(int[] o, CellsModel model)
    {
        int* m = stackalloc int[4];
        K.FillCells(m);
        model(m);
        o[0] = m[0];
        o[1] = m[1];
    }

    // Whether x op y is x without the call: T.false(x) for &&, T.true(x) for ||, never for &
    private static unsafe bool TestHolds(MacroForm form, CellHandle x) => form switch
    {
        MacroForm.ConditionalAnd => *x.Cell < 0,
        MacroForm.ConditionalOr => *x.Cell > 100,
        _ => false,
    };

    // h = x op Redirect(ref h, m + 1, m + 3) with the operator macro written as the call it expands to
    private static unsafe void ByValueVariableModel(MacroForm form, int* m)
    {
        var x = new CellHandle(m + 2);
        var h = new CellHandle(m);
        if (TestHolds(form, x))
        {
            h = x;
        }
        else
        {
            K.JoinCells(h, x, K.Redirect(ref h, m + 1, m + 3));
        }
    }

    private static unsafe void ByValueElementOutsideModel(int[] o, int y)
    {
        int* m = stackalloc int[4];
        K.FillCells(m);
        var x = new CellHandle(m + 2);
        var h = new[] { new CellHandle(m) };
        int i = y == 0 ? 1 : 0;
        K.JoinCells(h[i], x, new CellHandle(m + 3 + 0 * (100 / y)));
        o[0] = m[0];
        o[1] = m[1];
    }

    private static DifferentialCase CreateLeftThrowsByValueElementOutside(string kernel, DiffLaunch<int[], int> launch,
        MacroForm form) =>
        CreateMacro(
            kernel,
            inputs: static seed => new DiffBuffers()
                .In("o", new int[2], OutputPolicy.Exact)
                .InScalar("y", seed == 0 ? 0 : 4),
            launch: (b, s) => launch(b.Get<int>("o"), b.GetScalar<int>("y"),
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            model: (b, _) => LeftThrowsByValueElementOutsideModel(form, b.Get<int>("o"), b.GetScalar<int>("y")),
            seeds: [0, 1],
            thrown: seed => seed != 0 ? null
                : form == MacroForm.And
                    ? new ExceptionPolicy(typeof(IndexOutOfRangeException),
                        DiffPaths.CheckedPaths(checkedBuildOnlyOnCuda: true))
                    : new ExceptionPolicy(typeof(DivideByZeroException), DiffPaths.CheckedPaths()));

    // h[i] = <left> op new CellHandle(m + 3) with the operator macro written as the code it expands to
    private static unsafe void LeftThrowsByValueElementOutsideModel(MacroForm form, int[] o, int y)
    {
        int* m = stackalloc int[4];
        K.FillCells(m);
        var h = new[] { new CellHandle(m) };
        int i = y == 0 ? 1 : 0;
        if (form == MacroForm.And)
        {
            K.JoinCells(h[i], new CellHandle(m + 2 + 0 * (100 / y)), new CellHandle(m + 3));
        }
        else
        {
            var x = new CellHandle(m + 2 + 0 * (100 / y));
            if (TestHolds(form, x))
            {
                h[i] = x;
            }
            else
            {
                K.JoinCells(h[i], x, new CellHandle(m + 3));
            }
        }

        o[0] = m[0];
        o[1] = m[1];
    }

    // h[0] = RedirectElement(h, m + 1, m + 2) & RedirectElement(h, m + 1, m + 3): h[0] is read first, so m[0] = 37
    private static unsafe void ByValueElementBothOperandsModel(int* m)
    {
        var h = new[] { new CellHandle(m) };
        K.JoinCells(h[0], K.RedirectElement(h, m + 1, m + 2), K.RedirectElement(h, m + 1, m + 3));
    }

    // h[0] = x op RedirectElement(h, m + 1, m + 3)
    private static unsafe void ByValueElementModel(MacroForm form, int* m)
    {
        var x = new CellHandle(m + 2);
        var h = new[] { new CellHandle(m) };
        if (TestHolds(form, x))
        {
            h[0] = x;
        }
        else
        {
            K.JoinCells(h[0], x, K.RedirectElement(h, m + 1, m + 3));
        }
    }

    // h[0] = x op RedirectInElement(h, m + 1, m + 3) with a result passed as in; the test of x never holds
    private static unsafe void InElementModel(int* m)
    {
        var x = new InCellHandle(m + 2);
        var h = new InCellHandle[] { new(m) };
        K.JoinInCells(in h[0], x, K.RedirectInElement(h, m + 1, m + 3));
    }

    // s.Handle = x op Redirect(ref s.Handle, m + 1, m + 3)
    private static unsafe void ByValueFieldModel(MacroForm form, int* m)
    {
        var x = new CellHandle(m + 2);
        var s = new CellHolder { Handle = new CellHandle(m) };
        if (TestHolds(form, x))
        {
            s.Handle = x;
        }
        else
        {
            K.JoinCells(s.Handle, x, K.Redirect(ref s.Handle, m + 1, m + 3));
        }
    }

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

    // A kernel that stores T(i++ + y) & T(100 / y) (or &&) into the element i of a stack array, whose i is 2 when y = 0
    private static DifferentialCase CreateIndexWritten(string kernel, DiffLaunch<int[], int> launch) =>
        CreateMacro(
            kernel,
            inputs: static seed => new DiffBuffers()
                .In("o", new[] { 0 }, OutputPolicy.Exact)
                .InScalar("y", seed == 0 ? 0 : 4),
            launch: (b, s) => launch(
                b.Get<int>("o"), b.GetScalar<int>("y"),
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            model: ElementIndexWrittenModel,
            seeds: [0, 1],
            thrown: static seed => seed == 0 ? Throws<DivideByZeroException>() : null);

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
