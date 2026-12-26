using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The analyzers reject a <c>using</c> that device code cannot dispose: one whose scope holds a barrier, where the CPU
/// state machine would leave the scope and dispose the resource, and one whose resource is not a user struct.
/// </summary>
[Category(TestCategory.Compiler)]
public class UsingDiagnosticsTests
{
    private const string TestCase = "Diagnostics/UsingBarrierScope.cu.cs";

    // Line 30: in a using statement; line 34: after a using declaration of the body; line 42: after one of a nested
    // block; line 76: after a labeled one. BarrierOutsideUsingKernel (lines 48 to 58) is not reported.
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierInScopeOfUsing_BarrierInsideUsing_ReportsCuri0003AtBarrier(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 30, 13, 30, 30),
                (Analyzer, 34, 9, 34, 26),
                (Analyzer, 42, 13, 42, 30),
                (Analyzer, 76, 9, 76, 26)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "barrier in the scope of a using"));
    }

    // The branch whose lanes meet again after it, in the scope of the using declaration
    [Theory]
    [InlineData("Cpu", 1)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task ReconvergenceInScopeOfUsing_ExplicitStateMachine_ReportsCuri0062(string dialect, int expected)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/ReconvergenceInUsingScope.cu.cs", dialect);

        Assert.Equal(expected, diagnostics.Ranges(CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id).Count);
        Assert.Single(diagnostics.Ranges(CuriusDiagnostics.CpuStateMachineCannotKeepKernel.Id));
    }

    // Line 64: the class cannot be created (CURI0001), and the using has no struct to dispose (CURI0003, at 'var')
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingOfClass_DisposableClassResource_ReportsCreationAndResource(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal([(Analyzer, 64, 31, 64, 55)], diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 64, 16, 64, 19)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "not a user struct"));
    }
}
