using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// <c>new S(args)</c> becomes a factory function or a mapped device constructor; a constructor that is neither is
/// reported (CURI0003) at the creation instead of becoming aggregate initialization (#499).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class StructConstructorDiagnosticsTests
{
    private const string TestCase = "Diagnostics/StructConstructorUnsupported.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task VectorConstructorWithoutMapping_UnmappedConstructor_ReportsCuri0003AtCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // mutant: ObjectCreationHelper.Classify `: StructCreationKind.Unsupported` -> `: StructCreationKind.Braces` -> no
        // CURI0003 (every test of this class fails)
        Assert.Equal(
            [(Analyzer, 14, 17, 14, 56)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "constructor 'System.Numerics.Vector3(System.ReadOnlySpan<float>)' without a device equivalent"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConstructorFromAnotherAssembly_ForeignAssemblyConstructor_ReportsCuri0003AtCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 22, 23, 22, 82)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "constructor 'Kassyi.Curius.Core.GpuThreadContext(int, int, int, int, int, int, int, int, int, int, int, int)' without a device equivalent"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnsupportedConstructors_ConstructorAudit_ReportsOnlyUnsupportedConstructors(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(2, diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id).Count);
    }
}
