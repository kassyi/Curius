#nullable enable
using Kassyi.Curius.Compiler.Opening;

namespace Kassyi.Curius.Tests.Cpu.Opening;

/// <summary>
/// The analyzers and the generator with the switch on report what they report with it off: the same diagnostics, as many
/// times, at the same places of the user's source.
/// </summary>
[Category(TestCategory.Compiler)]
public class OpenedDiagnosticsTests
{
    // Behind the source, so that its lines stay; the statement makes the file one with an opened copy
    private const string OpenedFunction = """

        public static partial class OpenedBeside
        {
            [Kassyi.Curius.Core.GpuDeviceFunction]
            public static int Swap(int x, int y)
            {
                (x, y) = (y, x);
                return x * 10 + y;
            }
        }
        """;

    [Theory]
    [InlineData("Diagnostics/UnmarkedMethodCallLowered.cs", "Cpu")]
    [InlineData("Diagnostics/UnmarkedMethodCallLowered.cs", "Cuda")]
    [InlineData("Analyzers/IteratorInlineDepth_SadPath.cs", "Cpu")]
    [InlineData("Analyzers/IteratorInlineDepth_SadPath.cs", "Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Run_OpenedStatementBesideTheErrors_ReportsTheSame(string testCase, string dialect) =>
        await AssertSameAsync(RoslynTestUtility.ReadTestCase(testCase) + OpenedFunction, dialect, isOpened: true);

    [Theory]
    [InlineData("(x, y) = (p, Host(p));", true, "Cpu")]
    [InlineData("(x, y) = (p, Host(p));", true, "Cuda")]
    [InlineData("(x,\n y) = (Host(p),\n Host(y));", true, "Cpu")]
    [InlineData("if (ThreadIndex.X == 0) { (r[Share(r)], y) = (p, Share(r)); }", true, "Cpu")]
    [InlineData("if (ThreadIndex.X == 0) { (r[Share(r)], y) = (p, Share(r)); }", true, "Cuda")]
    [InlineData("(x, y, z) = (p, 1);", false, "Cpu")]
    [InlineData("(x, y, z) = (p, 1);", false, "Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Run_ErrorInTheStatement_ReportsTheSame(string statement, bool isOpened, string dialect) =>
        await AssertSameAsync($$"""
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                public static int Host(int value) => value;

                // An error where one thread runs alone (CURI0035), which an analyzer of its own reports
                [GpuDeviceFunction]
                public static int Share(int[] data)
                {
                    Gpu.GridStrideLoop(data.Length, i => data[i] *= 2);
                    return 0;
                }

                [GpuKernel]
                public static void RunKernel(int[] r, int p)
                {
                    int x = 0, y = 0, z = 0;
                    {{statement}}
                    r[0] = x + y + z;
                }
            }
            """, dialect, isOpened);

    private static async Task AssertSameAsync(string source, string dialect, bool isOpened)
    {
        var compilation = RoslynTestUtility.CreateCompilationAt("Kernels.cu.cs", source);
        var on = OpenedCompilations.TurnOn(compilation);

        var expected = await RunAsync(compilation, dialect, null);
        var actual = await RunAsync(on, dialect, OpenedCompilations.Options);

        Assert.Equal(isOpened, OpenedSources.Of(on) != on);
        Assert.NotEmpty(expected);
        Assert.DoesNotContain(expected, static diagnostic => diagnostic.Id == "AD0001");
        Assert.Equal(expected, actual);
    }

    private static async Task<ReportedDiagnostic[]> RunAsync(Compilation compilation, string dialect,
        CSharpParseOptions? parseOptions)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect, parseOptions: parseOptions);
        return run.Analyzer
            .Select(static diagnostic => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, diagnostic))
            .Concat(run.Generator.Select(static diagnostic =>
                ReportedDiagnostic.From(DiagnosticOrigin.Generator, diagnostic)))
            .OrderBy(static diagnostic => diagnostic.ToString(), StringComparer.Ordinal)
            .ToArray();
    }
}
