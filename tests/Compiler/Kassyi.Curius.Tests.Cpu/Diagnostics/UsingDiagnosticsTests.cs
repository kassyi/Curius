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

    // Line 30: in a using statement; line 34: after a using declaration of the body; line 41: in a nested block with a
    // using declaration after the barrier. BarrierOutsideUsingKernel (lines 48 to 58) is not reported.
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
                (Analyzer, 41, 13, 41, 30)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "barrier in the scope of a using"));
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

    // Lines 32, 44 and 57: a pattern variable, and a switch expression in front of the split, in a kernel and in a
    // device function. The lowering reports each one too: csc drops the diagnostics of the analyzer when a declaration
    // of the compilation has an error. LaterInitializerKernel is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierInInitializer_OrderCannotBeKept_ReportsCuri0003AtSplit(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/UsingSplitInitializer.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 32, 92, 32, 99),
                (DiagnosticOrigin.Generator, 32, 92, 32, 99),
                (Analyzer, 44, 67, 44, 74),
                (DiagnosticOrigin.Generator, 44, 67, 44, 74),
                (Analyzer, 57, 67, 57, 74),
                (DiagnosticOrigin.Generator, 57, 67, 57, 74)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "barrier in the scope of a using"));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.InternalCompilerError.Id));
    }
}
