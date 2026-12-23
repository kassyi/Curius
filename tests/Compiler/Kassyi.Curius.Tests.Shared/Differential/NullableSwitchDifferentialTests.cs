#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the switch statement on a <c>Nullable&lt;T&gt;</c>: the kernel runs its own C# as the oracle
/// on the managed, native and CUDA paths, with a null subject on some rows of the input.
/// </summary>
public class NullableSwitchDifferentialTests
{
    private const int Rows = 64;

    private static DifferentialCase Case(
        Int32RowsLaunch launch,
        string[] columns,
        Action<DiffBuffers, LaunchShape>? reference = null,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
            reference: reference,
            launchExpression: launchExpression);

    internal static readonly DifferentialCase s_casesAndDefault = Case(
        NullableSwitchDifferentialKernels.LaunchCasesAndDefaultKernel, ["result"]);

    internal static readonly DifferentialCase s_caseNull = Case(
        NullableSwitchDifferentialKernels.LaunchCaseNullKernel, ["result"]);

    internal static readonly DifferentialCase s_neither = Case(
        NullableSwitchDifferentialKernels.LaunchNeitherDefaultNorNullKernel, ["result"]);

    internal static readonly DifferentialCase s_gotoCaseNull = Case(
        NullableSwitchDifferentialKernels.LaunchGotoCaseNullKernel, ["result"]);

    internal static readonly DifferentialCase s_sharedSections = Case(
        NullableSwitchDifferentialKernels.LaunchSharedSectionsKernel, ["shared", "boolean", "wide"]);

    internal static readonly DifferentialCase s_nonIntegerSubject = Case(
        NullableSwitchDifferentialKernels.LaunchNonIntegerSubjectKernel, ["struct", "double", "single"]);

    internal static readonly DifferentialCase s_convertedSubject = Case(
        NullableSwitchDifferentialKernels.LaunchConvertedSubjectKernel, ["to_int", "to_nullable_int"]);

    // The C# execution cannot run a barrier, so the reference spells the sections that k = 0 to 4 take
    internal static readonly DifferentialCase s_convertedSubjectAcrossABarrier = Case(
        NullableSwitchDifferentialKernels.LaunchConvertedSubjectAcrossABarrierKernel,
        ["result"],
        reference: static (b, _) =>
        {
            var a = b.Get<int>("a");
            var dst = b.Get<int>("dst");
            for (var i = 0; i < dst.Length; i++)
            {
                dst[i] = ((((a[i] & 0xFF) * 5 + 1) * 5 + 4) * 5 + 2) * 25 + 3 * 5 + 4;
            }
        });

    // C# converts the subject once per switch: five times in the loop, and once less for the null subject of k = 0,
    // which the operator does not count
    internal static readonly DifferentialCase s_conversionCallsAcrossABarrier = Case(
        NullableSwitchDifferentialKernels.LaunchConversionCallsAcrossABarrierKernel,
        ["to_int", "to_int_calls", "nullable", "nullable_calls", "to_long", "to_long_calls"],
        reference: static (b, _) =>
        {
            var a = b.Get<int>("a");
            var dst = b.Get<int>("dst");
            for (var i = 0; i < a.Length; i++)
            {
                var result = ((((a[i] & 0xFF) * 5 + 4) * 5 + 1) * 5 + 2) * 25 + 3 * 5 + 4;
                dst[i * 6 + 0] = result;
                dst[i * 6 + 1] = 5;
                dst[i * 6 + 2] = result;
                dst[i * 6 + 3] = 4;
                dst[i * 6 + 4] = result;
                dst[i * 6 + 5] = 5;
            }
        });

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableSwitch_CasesAndDefault_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_casesAndDefault);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableSwitch_CaseNull_TakesTheNullSection() =>
        DifferentialRunner.Run(s_caseNull);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableSwitch_NeitherDefaultNorNull_SkipsTheSwitch() =>
        DifferentialRunner.Run(s_neither);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableSwitch_GotoCaseNull_JumpsToTheNullSection() =>
        DifferentialRunner.Run(s_gotoCaseNull);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableSwitch_NullSharingASectionAndOtherSubjectTypes_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_sharedSections);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableSwitch_StructAndFloatingPointSubjects_TakeTheNullAndDefaultSections() =>
        DifferentialRunner.Run(s_nonIntegerSubject);

    // mutant: the switch dispatches on the type of its expression, not on the governing type of its conversion
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableSwitch_SubjectConvertedByAUserDefinedOperator_SwitchesOnTheGoverningType() =>
        DifferentialRunner.Run(s_convertedSubject);

    // mutant: BranchRewriter judges the type of the expression, not the governing type -> CURI0003 on the native path
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableSwitch_SubjectConvertedToIntWithABarrierInASection_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_convertedSubjectAcrossABarrier);

    // mutant: SwitchStatementFlattener declares its temporary with var -> one call per case on the managed path
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableSwitch_SubjectConvertedWithABarrierInASection_CallsTheOperatorOncePerSwitch() =>
        DifferentialRunner.Run(s_conversionCallsAcrossABarrier);
}
