#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// CURI0041 follows the address of a <c>stackalloc</c> block by value: through calls, fields, tuples, memory and integers
/// (#3106 (A stackalloc pointer returned by a device function or kept in a struct field crosses a barrier without
/// CURI0041)).
/// </summary>
[Category(TestCategory.Compiler)]
public class CrossBarrierStackAddressAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task StackallocAddress_AnyCarrier_ReportedExactlyWhereHeld()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierStackAddressKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();
        var reports = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id)
            .ToList();

        Assert.NotEmpty(reports);
        var tree = reports[0].Location.SourceTree;
        Assert.NotNull(tree);
        var expected = tree.GetText().Lines
            .Select(static line => line.ToString())
            .Where(static line => line.EndsWith("// held", StringComparison.Ordinal) ||
                                  line.Contains("/* held */", StringComparison.Ordinal))
            .ToList();
        var actual = reports
            .Select(static d => d.Location.GetLineSpan().StartLinePosition.Line)
            .Order()
            .Select(line => tree.GetText().Lines[line].ToString())
            .ToList();

        Assert.Equal(expected, actual);
    }

    // The analysis must stay linear: with 2^n steps for a chain of n calls, or for a struct that contains itself twice,
    // this test does not end
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("new Link(s)", ".Next()", 64)]
    [InlineData("new Link(s + n", " + n", 400)]
    public async Task StackallocAddress_LongExpression_Reported(string start, string part, int count)
    {
        var value = start + string.Concat(Enumerable.Repeat(part, count)) + (start.EndsWith(')') ? "" : ")");
        var diagnostics = await GeneratorTestRunner.GetAnalyzerDiagnosticsAsync($$"""
            using Kassyi.Curius.Core;

            public struct Cycle
            {
                public Cycle First;
                public Cycle Second;
            }

            public unsafe struct Link
            {
                public int* Pointer;
                public Cycle Cycle;

                public Link(int* pointer)
                {
                    Pointer = pointer;
                }

                [GpuDeviceFunction]
                public readonly Link Next() => this;
            }

            public static unsafe partial class LongExpressionKernels
            {
                [GpuKernel]
                public static void LongExpressionKernel(int[] o, int n)
                {
                    int* s = stackalloc int[2];
                    Cycle c = default;
                    Link k = {{value}};
                    Gpu.SyncThreads();
                    o[0] = *k.Pointer;
                }
            }
            """, s_analyzer);

        Assert.Single(diagnostics,
            static d => d.Id == CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id);
    }
}
