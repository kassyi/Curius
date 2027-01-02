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
    [InlineData("(x, y) = (p, y); x = Wait(ref Pick(ref y));", true, "Cpu")]
    [InlineData("(x, y) = (p, y); x = Wait(ref Pick(ref y));", true, "Cuda")]
    [InlineData("(x, y) = (p, Wait(ref Pick(ref y)));", true, "Cpu")]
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

                [GpuDeviceFunction]
                public static ref int Pick(ref int value) => ref value;

                // A call of it with a reference that is no variable is an error of its call (CURI0062)
                [GpuDeviceFunction]
                public static int Wait(ref int value)
                {
                    Gpu.SyncThreads();
                    return value;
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

    // The statement could not be written: the build stops there, in a kernel and in a device function
    [Theory]
    [InlineData("Cpu", "GpuKernel")]
    [InlineData("Cpu", "GpuDeviceFunction")]
    [InlineData("Cuda", "GpuKernel")]
    [InlineData("Cuda", "GpuDeviceFunction")]
    [Scenario(TestScenario.SadPath)]
    public async Task Run_StatementThatFailedToOpen_IsAnInternalErrorAtTheStatement(string dialect, string attribute)
    {
        var source = $$"""
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                [{{attribute}}]
                public static void Failing(int[] r, int x, int y)
                {
                    (x, y) = (y, x);
                    r[1] = y;
                }

                [GpuKernel]
                public static void GoodKernel(int[] r) => r[0] = 7;
            }
            """;
        var compilation = OpenedCompilations.Create(source);
        var tree = compilation.SyntaxTrees.Last();
        var statement = tree.GetRoot().DescendantNodes().OfType<ExpressionStatementSyntax>().Last();
        var failed = Assert.Single(OpeningFailure.OpenOrMark(statement,
            static () => throw new InvalidOperationException("the test failed it")));
        compilation = compilation.ReplaceSyntaxTree(tree,
            tree.WithRootAndOptions(tree.GetRoot().ReplaceNode(statement, failed), tree.Options));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect,
            parseOptions: OpenedCompilations.Options);

        Assert.Empty(run.Analyzer.Where(static diagnostic => diagnostic.Id == "AD0001"));
        var error = Assert.Single(run.Generator, static diagnostic =>
            diagnostic.Id == CuriusDiagnostics.InternalCompilerError.Id);
        Assert.Contains("the test failed it", error.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(source.IndexOf("r[1] =", StringComparison.Ordinal), error.Location.SourceSpan.Start);
    }

    // The errors of a kernel at run time name the place the user wrote, on the IR route of the native C++ as well
    [Theory]
    [InlineData("")]
    [InlineData("curius-ir-cpp")]
    [Scenario(TestScenario.HappyPath)]
    public void Run_CheckInTheStatement_HasTheErrorSiteOfTheUser(string route)
    {
        var compilation = RoslynTestUtility.CreateCompilationAt("Kernels.cu.cs", """
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                [GpuKernel]
                public static void RunKernel(int[] r, int p, int q)
                {
                    int x, y;
                    (x, y) = (p + 1, p / q);
                    Gpu.SyncThreads();
                    r[0] = x + y;
                }
            }
            """);

        var expected = GetDivisionSites(compilation, route, isOn: false);

        Assert.NotEmpty(expected);
        Assert.Equal(expected, GetDivisionSites(compilation, route, isOn: true));
    }

    private static string[] GetDivisionSites(Compilation compilation, string route, bool isOn)
    {
        var features = new Dictionary<string, string>();
        if (route.Length > 0)
        {
            features.Add(route, "");
        }

        if (isOn)
        {
            features.Add(DeconstructionScope.Feature, "");
        }

        var options = new CSharpParseOptions(LanguageVersion.Preview).WithFeatures(features);
        foreach (var tree in compilation.SyntaxTrees)
        {
            compilation = compilation.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(tree.GetRoot(), options));
        }

        var (_, output, _) = GeneratorTestRunner.RunGenerator(compilation, "Cpu",
            new Dictionary<string, string> { ["build_property.CuriusNativeBarrierModel"] = "Stack" }, options);
        return output.SyntaxTrees
            .SelectMany(static tree => tree.GetRoot().DescendantNodes())
            .OfType<ObjectCreationExpressionSyntax>()
            .Select(static site => site.ToString())
            .Where(static site => site.Contains("CuriusErrorSite(", StringComparison.Ordinal) &&
                                  site.EndsWith("divide by zero.\")", StringComparison.Ordinal))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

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
