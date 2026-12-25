#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// CURI0039 follows the control flow graph: a local is reported when it is live right after a point where the
/// CPU dialects split the state machine (a barrier, a warp shuffle, a grid sync, a gap of a Gpu.SyncGrid body, a call
/// that suspends), on any path including the back edge of a loop
/// (#668 (A ref struct local that crosses a Gpu.SyncGrid gap is not diagnosed)).
/// </summary>
[Category(TestCategory.Compiler)]
public class CrossBarrierFlowAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierLocals_LiveAfterSplit_ReportedOnlyWhenLiveAfterSplit()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierFlowKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 31, 19, 31, 23),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 83, 19, 83, 23),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 93, 19, 93, 20),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 106, 23, 106, 24),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 143, 17, 143, 22),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 234, 19, 234, 23)
            ],
            actual);
    }

    // A pointer into a ref struct that the frame cannot keep: only a pointer that is read after the split is wrong
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierRefStructPointer_LiveAfterSplit_ReportedOnlyWhenLiveAfterSplit()
    {
        // The case binds: an invalid body builds no control flow graph and would report nothing
        const string testCase = "Analyzers/BarrierUsage/CrossBarrierRefStructPointerKernels.cu.cs";
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext(testCase);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = await GeneratorTestRunner.TestAnalyzer(testCase, s_analyzer).GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 20, 27, 20, 39),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 31, 27, 31, 33),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 44, 27, 44, 33)
            ],
            actual);
    }

    // The liveness follows the rule the lowering spills arguments by (SpilledArguments, #850): a span that an earlier
    // argument changes stays in place, so the call reads it again when it resumes
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierSpilledArgument_SpanChangedByEarlierArgument_ReportsChangedSpan()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierSpilledArgumentKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 27, 59, 27, 60),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 32, 63, 32, 64),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 41, 67, 41, 68)
            ],
            actual);
    }

    // A by-value ref struct parameter cannot be kept in the frame either: the CPU dialects pass the original argument
    // again when the state machine resumes, so a change made before a split point is lost (#965)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierRefStructParameters_ChangedBeforeAndLiveAfterSplit_ReportsDiagnostics()
    {
        // The case binds: an invalid body builds no control flow graph and would report nothing
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext("Analyzers/BarrierUsage/CrossBarrierRefStructParameterKernels.cu.cs");
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierRefStructParameterKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 32, 38, 32, 39),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 41, 51, 41, 53),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 51, 52, 51, 54),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 72, 54, 72, 55),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 84, 41, 84, 42),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 93, 46, 93, 47),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 102, 50, 102, 56),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 111, 51, 111, 57),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 171, 55, 171, 56),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 179, 55, 179, 56),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 195, 54, 195, 55),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 205, 19, 205, 23),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 213, 50, 213, 56),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 222, 56, 222, 62),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 231, 52, 231, 58),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 240, 60, 240, 66),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 249, 53, 249, 59),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 318, 66, 318, 67),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 326, 66, 326, 67),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 335, 74, 335, 75),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 345, 19, 345, 23),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 358, 59, 358, 60),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 366, 69, 366, 75),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 374, 55, 374, 61),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 399, 74, 399, 75),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 402, 9, 402, 38),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 407, 76, 407, 77)
            ],
            actual);
    }
}
