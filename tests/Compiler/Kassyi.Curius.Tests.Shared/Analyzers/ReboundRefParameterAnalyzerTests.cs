#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// CURI0083 follows a write through a by-reference parameter that the function bound to another variable
/// (<c>x = ref y</c>) to that variable, and a read through it back.
/// </summary>
[Category(TestCategory.Compiler)]
public class ReboundRefParameterAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    private const string KernelFile = "Analyzers/BarrierUsage/ReboundRefParameterKernels.cu.cs";

    // The complete list of the file, at the barrier or at the kernel's call of the function that holds it: 31 the
    // function reads the variable that the parameter names, 52 it reads through the parameter, 73 the variable that the
    // caller passed, 95 the element that the parameter names. Not reported: the function that writes the same value in
    // every thread
    // mutant: UniformityWriteTargets.Collect without RefBindings.IsRebound (31 is not reported)
    // mutant: UniformityValueReader.Evaluate without RefBindings.IsRebound (52 is not reported)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ReboundRefParameter_PerThreadValue_ReportsEveryDivergentRead()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(KernelFile, s_analyzer).GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine))
            .OrderBy(static d => d.StartLine)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 31),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 52),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 73),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 95)
            ],
            actual);
    }
}
