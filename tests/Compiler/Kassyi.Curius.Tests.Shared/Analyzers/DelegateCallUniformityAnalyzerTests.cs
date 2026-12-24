#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// A barrier under a condition on a local that a lambda writes: what counts is where the lambda is called, not where it
/// is created.
/// </summary>
[Category(TestCategory.Compiler)]
public class DelegateCallUniformityAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierUnderLocalWrittenByDelegate_OnlyVariantAtTheCall_IsReported()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/DelegateCallUniformityKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        // At the condition that sends threads out past the last barrier. 17: WrittenByCallKernel. 97: ReadsValueAtCallKernel,
        // after the call; the condition before it is not reported. 122: BranchInBodyKernel. 139: WritesArgumentKernel.
        // 157: MethodGroupResultKernel. 183: CalledByPartOfBlockKernel. 235: SetterRunsValueKernel.
        // 250: UnrolledContextKernel. 281: RefLocalContextKernel. 314: ConditionalContextKernel. 346: GetterContextKernel.
        // 364: PointerContextKernel. 396: ReferenceParameterContextKernel. 418: VariableContextKernel.
        // 487: VariantBranchContextKernel. 502: RecursiveWriteKernel. 548: SwapKernel. 594: VariantDeviceParameterContextKernel
        Assert.Equal(
            [
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 17),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 97),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 122),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 139),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 157),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 183),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 235),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 250),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 281),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 314),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 346),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 364),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 396),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 418),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 487),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 502),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 548),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 594)
            ],
            diagnostics
                .Select(static d => (d.Id, Line: d.Location.GetLineSpan().StartLinePosition.Line + 1))
                .OrderBy(static d => d.Line)
                .ToArray());
    }
}
