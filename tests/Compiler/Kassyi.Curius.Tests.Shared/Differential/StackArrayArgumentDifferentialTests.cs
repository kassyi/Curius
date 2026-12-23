#nullable enable
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Stack arrays passed to a local function or a delegate that hands them back or only reads them. CURI0091 does not
/// report these forms, so their value must equal what C# computes on every path.
/// </summary>
public class StackArrayArgumentDifferentialTests
{
    internal static readonly DifferentialCase s_handedBack = DelegateDifferentialCases.Case(
        StackArrayArgumentKernels.LaunchArgumentHandedBackKernel,
        [
            "lambda", "invoke", "copy", "local_function", "method_group", "one_of_two", "passed_lambda", "struct",
            "span_tail", "written_through",
        ]);

    internal static readonly DifferentialCase s_notStored = DelegateDifferentialCases.Case(
        StackArrayArgumentKernels.LaunchDelegateThatDoesNotStoreKernel,
        ["null_delegate", "crossed_names", "stored_parameter"]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StackArray_HandedBackByTheFunctionThatGetsIt_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_handedBack);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StackArray_PassedWithADelegateThatDoesNotStoreIt_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_notStored);
}
