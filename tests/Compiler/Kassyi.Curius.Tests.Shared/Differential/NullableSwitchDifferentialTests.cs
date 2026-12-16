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
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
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
}
