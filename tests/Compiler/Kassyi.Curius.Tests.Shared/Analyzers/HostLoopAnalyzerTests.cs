namespace Kassyi.Curius.Tests.Shared.Analyzers;

using Kassyi.Curius.Compiler.Diagnostics;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Threading.Tasks;
using Xunit;
using Kassyi.Curius.Tests.Shared.Helpers;

public class HostLoopAnalyzerTests : TranspilerTestBase
{
    private static readonly HostLoopAnalyzer s_analyzer = new();

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CURI-10", "Analyzers/HostLoop/AutoAllocateReturnInLoop_HostSide.cs", "CURI0015")]
    [InlineData("CURI-10", "Analyzers/HostLoop/DeconstructionLoop_SadPath.cs", "CURI0015")]
    public async Task HostLoopAnalyzer_HostLoopConstruct_ReportsExpectedWarning(
        string featureId,
        string testCasePath,
        string expectedErrorId)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsDiagnosticsAsync(expectedErrorId);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("CURI-10", "Analyzers/HostLoop/AutoAllocateReturn_SafePath.cs")]
    public async Task HostLoopAnalyzer_ValidLoop_ReportsNoWarnings(string featureId, string testCasePath)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task HostLoopAnalyzer_GeneratedLauncherInLoop_ReportsEveryFormOfCall()
    {
        var reported = await GetReportedAsync("Analyzers/HostLoop/LauncherNamedLikeKernel_HostSide.cs");

        // Through the type, a using static, a type alias, the launcher of a kernel named LaunchPad, and the bodies of
        // while, do and foreach statements. Positions are 0-based: start line, start column, end line, end column
        (int, int, int, int, string)[] expected =
        [
            (31, 26, 31, 62, "LaunchValueKernel"),
            (32, 33, 32, 53, "LaunchValueKernel"),
            (33, 27, 33, 53, "LaunchValueKernel"),
            (34, 31, 34, 65, "LaunchLaunchPad"),
            (40, 26, 40, 46, "LaunchValueKernel"),
            (45, 23, 45, 43, "LaunchValueKernel"),
            (50, 28, 50, 51, "LaunchValueKernel"),
        ];
        Assert.Equal(expected, reported);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task HostLoopAnalyzer_LauncherRunEveryTurn_ReportsConditionIteratorAndNestedInitializer()
    {
        var reported = await GetReportedAsync("Analyzers/HostLoop/LauncherEvaluatedEveryTurn_HostSide.cs");

        // The condition and the iterator of a for statement, the initializer of a for statement and the collection of a
        // foreach statement inside another loop, and the conditions of while and do statements
        (int, int, int, int, string)[] expected =
        [
            (16, 28, 16, 44, "LaunchMeasure"),
            (16, 54, 16, 70, "LaunchMeasure"),
            (24, 25, 24, 41, "LaunchMeasure"),
            (31, 15, 31, 35, "LaunchMeasure"),
            (39, 17, 39, 37, "LaunchMeasure"),
            (44, 30, 44, 46, "LaunchMeasure"),
        ];
        Assert.Equal(expected, reported);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Analyzers/HostLoop/LauncherNamedLikeKernel_SafePath.cs")]
    public async Task HostLoopAnalyzer_UserMethodWithLaunchPrefix_ReportsNothing(string testCasePath)
    {
        // A user method that starts with Launch, a class without kernels, and a launcher whose parameters or element type
        // do not match the kernel of its name are not generated launchers
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Analyzers/HostLoop/LauncherEvaluatedOnce_SafePath.cs")]
    public async Task HostLoopAnalyzer_ForInitializerAndForeachSource_ReportsNothing(string testCasePath)
    {
        // These positions run once, as the lambda and the local function in the loop are not run by it
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    // The metadata of the library does not show its private kernel; the public launcher carries the mark of the generator
    // mutant: IsLauncher does not ask for the mark (nothing reported)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task HostLoopAnalyzer_LauncherOfPrivateKernelInLibrary_ReportsTheCall()
    {
        var library = DeviceLibraryBuilder.Build("LauncherLib", null, """
            using Kassyi.Curius.Core;

            namespace LauncherLib;

            public static partial class Kernels
            {
                [GpuKernel]
                private static int MeasureKernel(int[] data) => data[0];
            }
            """);
        var consumer = DeviceLibraryBuilder.CreateConsumer("""
            public static class Host
            {
                public static void Run(int[] data)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        _ = LauncherLib.Kernels.LaunchMeasureKernel(data);
                    }
                }
            }
            """, library);
        var owner = consumer.GetTypeByMetadataName("LauncherLib.Kernels");
        Assert.NotNull(owner);
        Assert.Empty(owner.GetMembers("MeasureKernel"));
        Assert.Contains(owner.GetMembers("LaunchMeasureKernel"), static m => m.DeclaredAccessibility == Accessibility.Public);
        Assert.Empty(consumer.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        var diagnostics = await consumer.WithAnalyzers([s_analyzer]).GetAnalyzerDiagnosticsAsync();

        var reported = Assert.Single(diagnostics);
        Assert.Equal("CURI0015", reported.Id);
        var span = reported.Location.GetLineSpan();
        Assert.Equal(
            (6, 16, 6, 61),
            (span.StartLinePosition.Line, span.StartLinePosition.Character,
                span.EndLinePosition.Line, span.EndLinePosition.Character));
    }

    private static async Task<(int, int, int, int, string)[]> GetReportedAsync(string testCasePath)
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer).GetDiagnosticsAsync();
        Assert.All(diagnostics, static d => Assert.Equal("CURI0015", d.Id));
        return diagnostics
            .OrderBy(static d => d.Location.SourceSpan.Start)
            .Select(static d => (d.Location.GetLineSpan().StartLinePosition.Line,
                d.Location.GetLineSpan().StartLinePosition.Character,
                d.Location.GetLineSpan().EndLinePosition.Line,
                d.Location.GetLineSpan().EndLinePosition.Character,
                GetLauncherName(d.GetMessage())))
            .ToArray();
    }

    // The message names the launcher in single quotes: The method 'LaunchX' returns an auto-allocated array ...
    private static string GetLauncherName(string message)
    {
        var open = message.IndexOf('\'');
        var close = message.IndexOf('\'', open + 1);
        return message.AsSpan(open + 1, close - open - 1).ToString();
    }
}
