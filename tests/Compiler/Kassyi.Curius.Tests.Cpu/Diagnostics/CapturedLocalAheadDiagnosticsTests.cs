namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A local function that is written in front of the declaration of a local that it captures needs the local declared
/// first. A using variable cannot be, so it is CURI0003 at its declarator instead of a C++ that names it too early.
/// </summary>
[Category(TestCategory.Compiler)]
public class CapturedLocalAheadDiagnosticsTests
{
    private const string Cases = "Diagnostics/CapturedLocalAhead.cu.cs";
    private const string OutVariableCases = "Diagnostics/CapturedOutVariableAhead.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingVariable_CapturedByAFunctionUsedAbove_ReportsCuri0003AtDeclarator(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Cases, dialect);

        Assert.Equal(
            [
                (DiagnosticOrigin.Analyzer, 38, 19, 38, 69),
                (DiagnosticOrigin.Analyzer, 54, 19, 54, 69),
                (DiagnosticOrigin.Analyzer, 77, 19, 77, 69),
                (DiagnosticOrigin.Analyzer, 96, 19, 96, 69)
            ],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "local that a local function captures and uses above its declaration"));
        Assert.Equal(4, diagnostics.Length);
    }

    // The out variable of the initializer is captured, not the using variable: only the form C++ cannot declare is
    // refused
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OutVariableOfUsing_CapturedByAFunctionUsedAbove_ReportsOnlyTheRefStruct(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(OutVariableCases, dialect);

        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, 46, 19, 46, 83)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "local that a local function captures and uses above its declaration"));
        Assert.Single(diagnostics);
    }
}
