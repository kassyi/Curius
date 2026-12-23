namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// A span or array method that writes an operand, called in every thread of the block on the same elements of a span
/// that the whole block shares, is reported (CURI0132). The cases are in <c>TestCases/Analyzers/SharedSpanWrite</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class SharedSpanWriteTests : TranspilerTestBase
{
    private static readonly GpuKernelAnalyzer s_analyzer = new();

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public async Task SharedSpanWrite_EveryThreadWritesTheSameElements_ReportsTheCall(string dialect)
    {
        var reported = await GetReportedAsync("Analyzers/SharedSpanWrite/SharedSpanWriteForms.cs", dialect);

        // Start line, start column, end line, end column (0-based) of the call, the method and the shared root
        (int, int, int, int, string, string)[] expected =
        [
            (13, 8, 13, 28, "Sort", "data"),
            (19, 8, 19, 22, "Reverse", "data"),
            (25, 8, 25, 29, "Fill", "data"),
            (31, 8, 31, 33, "Clear", "data"),
            (37, 8, 37, 42, "CopyTo", "target"),
            (43, 8, 43, 24, "Sort", "data"),
            (49, 8, 49, 27, "Reverse", "data"),
            (55, 8, 55, 37, "Copy", "target"),
            (61, 8, 61, 27, "Fill", "data"),
            (67, 8, 67, 31, "Sort", "keys"),
            (75, 8, 75, 20, "Fill", "data"),
            (81, 8, 81, 47, "Sort", "data"),
            (87, 8, 87, 41, "Fill", "data"),
            (95, 12, 95, 37, "Fill", "data"),
            (108, 8, 108, 20, "Fill", "data"),
            (114, 8, 114, 48, "Fill", "data"),
            (122, 12, 122, 32, "Sort", "data"),
            (130, 8, 130, 19, "Sort", "data"),
            (136, 8, 136, 33, "Sort", "args.Data"),
            (142, 8, 142, 38, "Fill", "data"),
            (148, 8, 148, 60, "Fill", "data"),
            (154, 8, 154, 35, "Clear", "data"),
            (160, 8, 160, 33, "Reverse", "data"),
            (166, 8, 166, 59, "Copy", "target"),
            (172, 8, 172, 76, "Copy", "target"),
            (178, 8, 178, 32, "Fill", "data"),
            (184, 8, 184, 33, "Sort", "data"),
            (191, 8, 191, 58, "CopyTo", "target"),
            (197, 8, 197, 47, "CopyTo", "target"),
            (213, 8, 213, 20, "Clear", "data"),
            (228, 8, 228, 20, "Fill", "data"),
            (239, 8, 239, 38, "Fill", "data"),
            (245, 8, 245, 63, "Fill", "data"),
        ];
        Assert.Equal(expected, reported);
    }

    // mutant: SharedSpanRoots.ResolveKey adds the use of a variable only when it has several sources
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public async Task SharedSpanWrite_OneThreadOrOwnSliceOrUnknown_ReportsNothing(string dialect)
    {
        var reported = await GetReportedAsync("Analyzers/SharedSpanWrite/SharedSpanWriteSafe.cs", dialect);

        Assert.Empty(reported);
    }

    // The static form of a view call can name its arguments in any order. Only the first kernel writes the same
    // elements in every thread
    // mutant: SharedSpanRoots takes the first written argument for the memory
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public async Task SharedSpanWrite_StaticViewCallWithReorderedArguments_ReportsTheSharedOneOnly(string dialect)
    {
        const string Source = """
            using System;
            using Kassyi.Curius.Core;

            public static partial class StaticViewKernels
            {
                [GpuKernel]
                public static void SharedKernel(int[] data)
                {
                    MemoryExtensions.AsSpan(start: 4, array: data).Fill(0);
                }

                [GpuKernel]
                public static void OwnKernel(int[] data)
                {
                    MemoryExtensions.AsSpan(length: 4, start: ThreadIndex.X * 4, array: data).Fill(0);
                }
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(Source, dialect);

        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, 9, 9, 9, 63)],
            diagnostics.Ranges(CuriusDiagnostics.SharedSpanWrittenByEveryThread.Id));
    }

    // The warning is the only report: a span of a pointer has a device form in any order of its arguments
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public async Task SharedSpanWrite_PointerSpanWithReorderedArguments_ReportsTheSharedOneOnly(string dialect)
    {
        const string Source = """
            using System;
            using Kassyi.Curius.Core;

            public static unsafe partial class PointerSpanKernels
            {
                [GpuKernel]
                public static void SharedKernel(int* p)
                {
                    new Span<int>(length: 4, pointer: p).Fill(0);
                }

                [GpuKernel]
                public static void OwnKernel(int* p)
                {
                    new Span<int>(length: 4, pointer: p + ThreadIndex.X * 4).Fill(0);
                }
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(Source, dialect);

        var reported = Assert.Single(diagnostics);
        Assert.Equal(
            (CuriusDiagnostics.SharedSpanWrittenByEveryThread.Id, 9, 9, 9, 53),
            (reported.Id, reported.StartLine, reported.StartColumn, reported.EndLine, reported.EndColumn));
    }

    // Each variable names the one before it in both branches: following every branch doubles the work 28 times
    // mutant: SharedSpanRoots.Resolve does not count the resolved expressions (the run does not end)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task SharedSpanWrite_LongChainOfConditionalAliases_EndsWithoutAReport()
    {
        var chain = string.Join(
            Environment.NewLine,
            Enumerable.Range(1, 28).Select(static i => $"var s{i} = flag ? s{i - 1} : s{i - 1};"));
        var source = $$"""
            using System;
            using Kassyi.Curius.Core;

            public static partial class AliasChainKernels
            {
                [GpuKernel]
                public static void ChainKernel(int[] data, bool flag)
                {
                    var s0 = data.AsSpan();
                    {{chain}}
                    s28.Clear();
                }
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(source, "Cuda");

        Assert.DoesNotContain(diagnostics, static d =>
            d.Id == CuriusDiagnostics.SharedSpanWrittenByEveryThread.Id || d.Id == "AD0001");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task SharedSpanWrite_Report_NamesTheCallAndTheSpanAndTheFix()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/SharedSpanWrite/SharedSpanWriteForms.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var first = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.SharedSpanWrittenByEveryThread.Id)
            .OrderBy(static d => d.Location.SourceSpan.Start)
            .First();

        Assert.Equal(DiagnosticSeverity.Warning, first.Severity);
        Assert.Equal(
            "'Sort' writes the same elements of 'data' from every thread of the block that reaches it, which is a " +
            "data race. Run it on one thread (Gpu.SingleThread runs it once per launch, " +
            "a condition on ThreadIndex once per block), or give each thread its own slice.",
            first.GetMessage());
    }

    private static async Task<(int, int, int, int, string, string)[]> GetReportedAsync(string testCasePath,
        string dialect)
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer(testCasePath, s_analyzer)
            .WithDialect(dialect)
            .GetDiagnosticsAsync();
        return diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.SharedSpanWrittenByEveryThread.Id)
            .Select(static d => (d, Name: GetQuoted(d.GetMessage(), 0), Root: GetQuoted(d.GetMessage(), 1)))
            .OrderBy(static r => r.d.Location.SourceSpan.Start)
            .ThenBy(static r => r.Root, StringComparer.Ordinal)
            .Select(static r => (r.d.Location.GetLineSpan().StartLinePosition.Line,
                r.d.Location.GetLineSpan().StartLinePosition.Character,
                r.d.Location.GetLineSpan().EndLinePosition.Line,
                r.d.Location.GetLineSpan().EndLinePosition.Character,
                r.Name,
                r.Root))
            .ToArray();
    }

    // The nth single-quoted word of the message
    private static string GetQuoted(string message, int ordinal)
    {
        var end = -1;
        var start = 0;
        for (var i = 0; i <= ordinal; i++)
        {
            start = message.IndexOf('\'', end + 1) + 1;
            end = message.IndexOf('\'', start);
        }

        return message.AsSpan(start, end - start).ToString();
    }
}
