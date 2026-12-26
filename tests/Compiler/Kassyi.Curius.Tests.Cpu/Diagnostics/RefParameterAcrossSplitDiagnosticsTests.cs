using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A by-reference parameter that a device function binds to another variable (<c>x = ref y</c>) and uses after a split:
/// the state machine passes the reference of the caller again when it resumes, so the binding is CURI0039 at the
/// parameter, as a <c>ref</c> local is (<see cref="RefLocalAcrossSplitDiagnosticsTests"/>).
/// </summary>
[Category(TestCategory.Compiler)]
public class RefParameterAcrossSplitDiagnosticsTests
{
    // The seven functions marked "Reported" in the test case and none of the others
    // mutant: LivenessRecorder.IsTrackedParameter without RefBindings.IsRebound (nothing is reported)
    // mutant: LivenessAssignments.IsWrittenWhole without the by-reference arm (WrittenAfter is not reported)
    // mutant: FlowCaptureTable.IndexOfWholeParameter without isRefAssignment (ValueWrittenBefore is reported; without
    // the one of the capture, EitherValueWrittenBefore)
    // mutant: LivenessAssignments.IsRefAssignmentLeft without the capture (BoundAgainToEither is reported)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefParameter_BindingUsedAfterASplit_ReportsCuri0039AtTheParameter(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/RefParameterAcrossSplit.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 12, 45, 12, 46),
                (Analyzer, 21, 41, 21, 42),
                (Analyzer, 30, 49, 30, 50),
                (Analyzer, 39, 45, 39, 46),
                (Analyzer, 48, 46, 48, 47),
                (Analyzer, 61, 44, 61, 45),
                (Analyzer, 76, 44, 76, 45)
            ],
            diagnostics.Ranges(CuriusDiagnostics.CrossBarrierRefStructProhibited.Id));
    }
}
