#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// The barrier analyzer recognizes the synchronization intrinsics and the inlined macros by symbol, however they are
/// spelled: a <c>using</c> alias, <c>using static</c> or a fully qualified name, and not a user's type of the same name
/// (#503).
/// </summary>
[Category(TestCategory.Compiler)]
public class BarrierSpellingAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task SpelledBarriers_SuspendingOrDivergentBarrierCalls_ReportedWithExactSpans()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/SyncSpellingAnalyzerKernels.cu.cs");

        Assert.Equal(
            [
                (CuriusDiagnostics.ExternalBarrierCallProhibited.Id, 15, 9, 15, 22),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 24, 13, 24, 26),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 37, 13, 37, 28),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 53, 13, 53, 28),
                (CuriusDiagnostics.IteratorBodyConstructNotSupported.Id, 65, 26, 65, 63),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 78, 13, 78, 23)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task SpelledForUnrollBody_InlinedSuspendingCall_ReportsCURI0062()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/MacroSpellingSuspendingCallKernels.cu.cs");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 38, 60, 38, 107)
            ],
            actual);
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
