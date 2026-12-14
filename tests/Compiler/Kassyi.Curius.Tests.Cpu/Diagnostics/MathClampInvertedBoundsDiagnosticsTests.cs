using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// CURI0122: a <c>Math.Clamp</c> whose <c>min</c> and <c>max</c> are constants with <c>min &gt; max</c> is an error at
/// the call, on every dialect, as .NET throws <c>ArgumentException</c> whenever it runs. Equal bounds, NaN and
/// <c>-0.0</c> do not throw, and a bound known only at run time is checked when the call runs (#718).
/// </summary>
[Category(TestCategory.Compiler)]
public class MathClampInvertedBoundsDiagnosticsTests
{
    private const string SadPath = "Diagnostics/MathClampInvertedBounds.cu.cs";

    // Lines 18 to 23: literals, const field and local, long, byte, double, named arguments. Line 28: a device function.
    // Lines 48 and 49: infinite bounds. Line 50: float bounds. AcceptedBoundsKernel (lines 35 to 40) is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InvertedConstantBounds_EveryForm_ReportsCuri0122AtTheCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(SadPath, dialect);

        Assert.Equal(
            [
                (Analyzer, 18, 16, 18, 39),
                (Analyzer, 19, 16, 19, 52),
                (Analyzer, 20, 16, 20, 41),
                (Analyzer, 21, 16, 21, 51),
                (Analyzer, 22, 16, 22, 43),
                (Analyzer, 23, 16, 23, 56),
                (Analyzer, 28, 57, 28, 80),
                (Analyzer, 48, 16, 48, 82),
                (Analyzer, 49, 16, 49, 60),
                (Analyzer, 50, 16, 50, 42)
            ],
            diagnostics.Ranges(CuriusDiagnostics.MathClampMinGreaterThanMax.Id));
        var messages = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.MathClampMinGreaterThanMax.Id)
            .Select(static d => d.Message)
            .ToList();
        Assert.Equal(
            "Math.Clamp is called with min 10 greater than max 5, so the call always throws ArgumentException. " +
            "If the bounds are swapped, write Math.Clamp(value, 5, 10).",
            messages[0]);
        Assert.Contains("min 1 greater than max 0.5", messages[4]);
        // An infinity has no literal: the message names it by its constant, so the swapped call it suggests is C#
        Assert.Equal(
            "Math.Clamp is called with min double.PositiveInfinity greater than max double.NegativeInfinity, so the " +
            "call always throws ArgumentException. If the bounds are swapped, write " +
            "Math.Clamp(value, double.NegativeInfinity, double.PositiveInfinity).",
            messages[7]);
        Assert.Contains("min 0f greater than max float.NegativeInfinity", messages[8]);
        // A float bound carries the f suffix: without it the suggested call would pick the double overload
        Assert.Contains("min 1f greater than max 0.5f", messages[9]);
        Assert.Contains("write Math.Clamp(value, 0.5f, 1f).", messages[9]);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InvertedConstantBounds_DiagnosticSeverity_ReportsError(string dialect)
    {
        var (_, analyzer, _) =
            await KernelDiagnostics.GetDiagnosticsAsync(RoslynTestUtility.ReadTestCase(SadPath), dialect);

        var reported = analyzer
            .Where(static d => d.Id == CuriusDiagnostics.MathClampMinGreaterThanMax.Id)
            .ToList();

        Assert.Equal(10, reported.Count);
        Assert.All(reported, static d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }
}
