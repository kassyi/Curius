using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The analyzers reject a <c>using</c> that device code cannot dispose: one whose scope holds a barrier, where the CPU
/// state machine would leave the scope and dispose the resource, and one whose resource is not a user struct.
/// </summary>
[Category(TestCategory.Compiler)]
public class UsingDiagnosticsTests
{
    private const string TestCase = "Diagnostics/UsingBarrierScope.cu.cs";

    // Line 30: in a using statement; line 34: after a using declaration of the body; line 42: after one of a nested
    // block. BarrierOutsideUsingKernel (lines 48 to 58) is not reported.
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierInScopeOfUsing_BarrierInsideUsing_ReportsCuri0003AtBarrier(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 30, 13, 30, 30),
                (Analyzer, 34, 9, 34, 26),
                (Analyzer, 42, 13, 42, 30)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "barrier in the scope of a using"));
    }

    // Line 24: a barrier after a labeled declaration; line 36: the later initializer of a declaration in a checked block;
    // line 48: of one after a barrier in a nested block. The CUDA build runs them on the GPU
    [Theory]
    [InlineData("Cpu", 3)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task SplitOfUsingDeclaration_ExplicitStateMachine_IsReportedAtTheCall(string dialect, int expected)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/UsingSplitOrder.cu.cs", dialect);

        var calls = diagnostics.Ranges(CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);
        Assert.Equal(expected == 0 ? [] : [24, 36, 48], calls.Select(static c => c.StartLine));
        Assert.Equal(expected, diagnostics.Ranges(CuriusDiagnostics.CpuStateMachineCannotKeepKernel.Id).Count);
    }

    // Line 32: a params Dispose; line 41: one that takes the line of the caller. C# binds both, not the interface
    // mutant: UsingDisposeLookup.HasUnsupportedPattern returning false (the interface is called without a diagnostic)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingOfRefStruct_ParamsOrCallerInfoDispose_ReportsCuri0003AtType(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/UsingDisposeParameters.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 32, 16, 32, 19), (Analyzer, 41, 15, 41, 18)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'params' or a caller-info parameter"));
    }

    // Line 64: the class cannot be created (CURI0001), and the using has no struct to dispose (CURI0003, at 'var')
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingOfClass_DisposableClassResource_ReportsCreationAndResource(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal([(Analyzer, 64, 31, 64, 55)], diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 64, 16, 64, 19)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "not a user struct"));
    }
}
