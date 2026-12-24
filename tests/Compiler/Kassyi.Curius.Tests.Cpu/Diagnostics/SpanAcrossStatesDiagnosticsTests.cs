namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A span local that the CPU state machine declares again on every resume cannot carry a value from one state into
/// another. The generator finds it on the lowered state machine and reports CURI0039 at the declaration, also for the
/// splits that the analyzer's flow graph does not have: a loop around a barrier, a span written through <c>out</c> by a
/// call that suspends, and the reconvergence point that <c>Warp.ActiveMask()</c> adds.
/// </summary>
[Category(TestCategory.Compiler)]
public class SpanAcrossStatesDiagnosticsTests
{
    private const string TestCase = "Diagnostics/SpanAcrossStates.cu.cs";
    private const string ArgumentTestCase = "Diagnostics/RefStructArgumentAcrossStates.cu.cs";

    private static string Curi0039 => CuriusDiagnostics.CrossBarrierRefStructProhibited.Id;

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task SpanLocal_CarriedIntoAnotherState_ReportsCuri0039FromTheGeneratorAtTheDeclaration()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu");

        // mutant: SpanAcrossStates.Find without RemoveReportedByAnalyzer -> the first span is reported twice
        // mutant: SpanAcrossStates.EventWalker.VisitArgument counting the out argument of a suspending call as a write
        // -> the second one is lost
        // mutant: SpanAcrossStates.EventWalker.VisitArgument counting no out argument as a write -> the span that
        // WrittenByOutInLoop writes in every iteration is reported
        // mutant: OutParameterSplit.IsWrittenBeforeASplit always true -> the out of a suspending call is
        // never a write, and WrittenAfterTheCalleesBarrier is reported
        // mutant: OutParameterSplit.IsWrittenBeforeASplit always false -> the out of a suspending call is
        // always a write, and the three suspending out forms are not reported
        // mutant: SpanAcrossStates.EventWalker.VisitBlock without the early return -> UsedInOtherBranch is reported
        // mutant: SpanAcrossStates.StateEvents.AddJump recording every jump before the first access -> the span of
        // WrittenBeforeTheJumpIntoALoop, written before its goto case, is reported
        // Declared before a loop that has a barrier (the analyzer reports it, so the generator does not repeat it),
        // written through out by a suspending call whose callee writes it and then splits (before its barrier, before a
        // nested suspending call, or before a barrier on one branch), and live only across a reconvergence point; the
        // other spans are written by a callee after its last barrier, declared in a loop body, created again after a
        // barrier, written through out by a call that does not suspend, used only on the branch without the barrier, or
        // written before the goto case that leads to the state that reads them, and are not reported
        Assert.Equal(
            [
                (DiagnosticOrigin.Analyzer, 18, 19, 18, 22),
                (DiagnosticOrigin.Generator, 40, 35, 40, 36),
                (DiagnosticOrigin.Generator, 49, 19, 49, 20),
                (DiagnosticOrigin.Generator, 173, 54, 173, 55),
                (DiagnosticOrigin.Generator, 197, 63, 197, 64)
            ],
            diagnostics.Ranges(Curi0039));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task SpanLocal_CarriedIntoAnotherState_IsNotReportedByTheGeneratorOnTheCudaDialect()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cuda");

        // The CUDA dialect keeps every thread on the GPU and splits nothing (#929): only the analyzer reports
        Assert.Equal([(DiagnosticOrigin.Analyzer, 18, 19, 18, 22)], diagnostics.Ranges(Curi0039));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefStructArgument_WithoutCpuStacks_ReportsCuri0039WithTheTextOfTheArgument()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ArgumentTestCase, "Cpu");

        // mutant: SpanAcrossStates.EventWalker.TryGetKey asking for a symbol -> nothing is reported (CS1061 in a build)
        // mutant: StateMachineOnlyFormFinder.GetReportedName always the identifier -> __curius_arg_temp_0 in the message
        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 34, 21, 37, 10),
                (DiagnosticOrigin.Generator, 44, 22, 44, 39)
            ],
            diagnostics.Ranges(Curi0039));
        var messages = diagnostics.Where(static d => d.Id == Curi0039).Select(static d => d.Message).ToArray();
        Assert.Contains("'new ArgumentCursor { Position = t }'", messages[0], StringComparison.Ordinal);
        Assert.Contains("'data.AsSpan(t, 1)'", messages[1], StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefStructArgument_WithCpuStacks_IsNotReported()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(ArgumentTestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(
            compilation, "Cpu",
            new Dictionary<string, string> { ["build_property.CuriusNativeStacksAvailable"] = "true" });

        Assert.DoesNotContain(run.Analyzer.Concat(run.Generator), static d => d.Severity == DiagnosticSeverity.Error);
    }
}
