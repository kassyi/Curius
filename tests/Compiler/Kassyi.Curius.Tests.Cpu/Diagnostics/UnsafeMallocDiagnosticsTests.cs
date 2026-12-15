using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>CURI0029 comes from the kernel analyzer, for the call of <c>Gpu.Unsafe.Malloc</c> only.</summary>
[Category(TestCategory.Compiler)]
public class UnsafeMallocDiagnosticsTests
{
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MallocCall_KernelAndDeviceFunction_ReportsCuri0029(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/UnsafeMallocWarning.cu.cs", dialect);

        // The calls of Free and the suppressed kernel report nothing
        Assert.Equal(
            [(Analyzer, 10, 23, 10, 44), (Analyzer, 18, 28, 18, 48)],
            diagnostics.Ranges(CuriusDiagnostics.ManualUnmanagedAllocation.Id));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManualUnmanagedAllocation_DiagnosticSeverity_ReportsWarning()
    {
        Assert.Equal(DiagnosticSeverity.Warning, CuriusDiagnostics.ManualUnmanagedAllocation.DefaultSeverity);
    }
}
