#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// Shapes that the barrier uniformity analysis once missed or misjudged: a count that a divergent loop leaves behind,
/// a field of a struct local.
/// </summary>
[Category(TestCategory.Compiler)]
public class UniformityReviewAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ReviewedShapes_DivergentBarrierKernels_AreReported()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/UniformityReviewKernels.cu.cs");

        // 27 / 46: a value counted in a loop whose exit test diverges. 61: a field of a struct local. 75 / 80 / 85: narrowing
        // conversions of the thread index. 108: the thread index passed through a local. 131-141: divisions that overflow
        // (C# throws). A divergent branch is a warning in every form: whether it diverges depends on the launch (#772
        // review). 120: a barrier in a GridStrideLoop body, the error. 152-222: ||, ?: and a tautology, where another
        // path from the branch still reaches the barrier; without a barrier after the if the threads that skip it only
        // leave (CURI0084 at the condition that sends them out), with one they meet it (CURI0083)
        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 27, 13, 27, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 46, 13, 46, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 61, 13, 61, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 75, 13, 75, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 80, 13, 80, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 85, 13, 85, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 108, 9, 108, 24),
                (CuriusDiagnostics.DivergentBarrierProhibited.Id, 120, 13, 120, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 131, 13, 131, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 136, 13, 136, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 141, 13, 141, 30),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 152, 13, 152, 31),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 167, 13, 167, 30),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 180, 13, 180, 31),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 180, 35, 180, 53),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 195, 13, 195, 30),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 207, 13, 207, 31),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 222, 13, 222, 30)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierInUnsplitBody_UnsplitContext_ReportsReasonDiagnostic()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/UniformityReviewKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var unsplit = diagnostics.Single(static d => d.Location.GetLineSpan().StartLinePosition.Line == 119);
        Assert.Equal(CuriusDiagnostics.DivergentBarrierProhibited.Id, unsplit.Id);
        Assert.Contains("cannot be called in a lambda or local function", unsplit.GetMessage(), StringComparison.Ordinal);
        var divergent = diagnostics.Single(static d => d.Location.GetLineSpan().StartLinePosition.Line == 84);
        Assert.Equal(CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, divergent.Id);
    }

    private static async Task<IReadOnlyList<(string Id, int StartLine, int StartCol, int EndLine, int EndCol)>> RunAsync(
        string relativeTestCasePath)
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(relativeTestCasePath, s_analyzer).GetDiagnosticsAsync();

        return diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToList();
    }
}
