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

        // At the condition that sends threads out past the last barrier, one for each kernel whose condition is marked
        // "reported"; the first condition of ReadsValueAtCallKernel, before the call, is not
        Assert.Equal(
            [
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 18), // WrittenByCallKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 98), // ReadsValueAtCallKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 123), // BranchInBodyKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 140), // WritesArgumentKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 158), // MethodGroupResultKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 184), // CalledByPartOfBlockKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 236), // SetterRunsValueKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 251), // UnrolledContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 282), // RefLocalContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 315), // ConditionalContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 347), // GetterContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 365), // PointerContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 397), // ReferenceParameterContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 419), // VariableContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 488), // VariantBranchContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 503), // RecursiveWriteKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 549), // SwapKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 595), // VariantDeviceParameterContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 613), // SetterRunsCombinedValueKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 632), // SetterRunsDeconstructedValueKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 651), // SetterRunsConditionalValueKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 675), // SelectorCallCountKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 690), // GridStrideContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 707), // RunsInBranchOfBodyKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 726), // ElementContextKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 740), // MethodGroupSelectorKernel
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 756) // PointerContextWriteKernel
            ],
            diagnostics
                .Select(static d => (d.Id, Line: d.Location.GetLineSpan().StartLinePosition.Line + 1))
                .OrderBy(static d => d.Line)
                .ToArray());
    }
}
