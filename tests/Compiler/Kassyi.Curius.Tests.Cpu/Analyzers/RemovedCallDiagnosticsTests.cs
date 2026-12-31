using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// A call that C# removes, its arguments included, never runs, so the barrier and iterator diagnostics do not look
/// inside it; the twin that C# keeps is still reported, at the same place.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class RemovedCallDiagnosticsTests
{
    private static readonly ImmutableArray<DiagnosticAnalyzer> s_analyzers =
    [
        new GpuKernelAnalyzer(),
        new BarrierUsageAnalyzer()
    ];

    private static async Task<IReadOnlyList<(string Id, int StartLine, int StartCol, int EndLine, int EndCol)>>
        GetSpansAsync(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/RemovedCallDiagnostics.cs"));
        var options = new AnalyzerOptions(
            ImmutableArray<AdditionalText>.Empty,
            new TestAnalyzerConfigOptionsProvider(dialect));
        var diagnostics = await compilation
            .WithAnalyzers(s_analyzers, options)
            .GetAnalyzerDiagnosticsAsync();
        return diagnostics
            .Select(static d =>
            {
                var span = d.Location.GetLineSpan().Span;
                return (d.Id, span.Start.Line + 1, span.Start.Character + 1, span.End.Line + 1, span.End.Character + 1);
            })
            .OrderBy(static s => s.Item2)
            .ThenBy(static s => s.Item3)
            .ThenBy(static s => s.Id)
            .ToList();
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task BarrierDiagnostics_RemovedCalls_ReportOnlyTheKeptTwins(string dialect)
    {
        var actual = await GetSpansAsync(dialect);

        Assert.Equal(
            [
                (CuriusDiagnostics.IteratorBodyConstructNotSupported.Id, 26, 14, 26, 36),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 52, 13, 52, 19),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 68, 14, 68, 19),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 86, 33, 86, 55),
                (CuriusDiagnostics.DivergentDynamicSharedMemory.Id, 107, 21, 107, 34),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 126, 13, 126, 19),
                (CuriusDiagnostics.UnsupportedSyntax.Id, 126, 28, 126, 40),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 126, 28, 126, 40),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 145, 41, 145, 63),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 171, 28, 171, 49)
            ],
            actual);
    }
}
