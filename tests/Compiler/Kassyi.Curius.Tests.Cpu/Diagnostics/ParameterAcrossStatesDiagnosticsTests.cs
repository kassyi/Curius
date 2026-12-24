namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A parameter that a state of the CPU state machine changes and a state after a split reads. The generator finds it on
/// the lowered state machine and reports CURI0039 at the parameter, for the splits that the analyzer's flow graph does
/// not show: a call that suspends after an operand of its statement was evaluated, and the reconvergence point that
/// <c>Warp.ActiveMask()</c> adds.
/// </summary>
[Category(TestCategory.Compiler)]
public class ParameterAcrossStatesDiagnosticsTests
{
    private const string TestCase = "Diagnostics/ParameterAcrossStates.cu.cs";

    private static string Curi0039 => CuriusDiagnostics.CrossBarrierRefStructProhibited.Id;

    // The eight functions marked "Reported" in the test case and none of the others
    // mutant: ParameterAcrossStates.IsLive without the resumes and jumps -> ReadBehindABranch is lost
    // mutant: ParameterAcrossStates.IsLive keeping a replacement when its branch ends -> BoundAgainOnOnePath is lost
    // mutant: ParameterAcrossStates.EventWalker.RunsAlways always true -> BoundAgainInAnArm is lost
    // mutant: ParameterAcrossStates.EventWalker.RunsAlways always false -> BoundAgain and ReplacedWhole are reported
    // mutant: ParameterAcrossStates.LosesChange without the check of changed -> OnlyRead is reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Parameter_ChangedBeforeASplitAndReadAfterIt_ReportsCuri0039FromTheGeneratorAtTheParameter()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 29, 47, 29, 48),
                (DiagnosticOrigin.Generator, 37, 51, 37, 52),
                (DiagnosticOrigin.Generator, 42, 48, 42, 49),
                (DiagnosticOrigin.Generator, 50, 49, 50, 50),
                (DiagnosticOrigin.Generator, 58, 48, 58, 49),
                (DiagnosticOrigin.Generator, 72, 53, 72, 54),
                (DiagnosticOrigin.Generator, 85, 51, 85, 52),
                (DiagnosticOrigin.Generator, 94, 51, 94, 52)
            ],
            diagnostics.Ranges(Curi0039));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Parameter_ChangedBeforeASplitAndReadAfterIt_IsNotReportedOnTheCudaDialect()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cuda");

        Assert.Empty(diagnostics.Ranges(Curi0039));
    }
}
