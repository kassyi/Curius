namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A local function that is written in front of the declaration of a local that it captures needs the local declared
/// first. A using variable cannot be, so it is CURI0003 at its declarator instead of a C++ that names it too early.
/// </summary>
[Category(TestCategory.Compiler)]
public class CapturedLocalAheadDiagnosticsTests
{
    private const string Cases = "Diagnostics/CapturedLocalAhead.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingVariable_CapturedByAFunctionUsedAbove_ReportsCuri0003AtDeclarator(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Cases, dialect);

        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, 32, 19, 32, 69)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "local that a local function captures and uses above its declaration"));
        Assert.True(diagnostics.Length == 1, string.Join("\n", diagnostics.Select(static d => $"{d.Id} {d.Origin} {d.StartLine}:{d.StartColumn}-{d.EndLine}:{d.EndColumn} {d.Message}")));
    }
}
