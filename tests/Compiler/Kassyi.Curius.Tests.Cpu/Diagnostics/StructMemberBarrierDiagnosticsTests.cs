using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A struct accessor or operator that waits at <c>Gpu.SyncThreads()</c> runs on stacks only, so CURI0062 is reported at
/// its call in a method that runs on the CPU state machine, and nowhere else. A CUDA thread waits in any call.
/// </summary>
[Category(TestCategory.Compiler)]
public class StructMemberBarrierDiagnosticsTests
{
    private const string TestCase = "Diagnostics/StructMemberBarrier.cs";

    private static readonly string Id = CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id;

    // A kernel that asks for the state machine is told on every dialect that it cannot have it
    private static readonly string CannotKeepId = CuriusDiagnostics.CpuStateMachineCannotKeepKernel.Id;

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task StructMemberBarrier_CalledOnTheStateMachine_ReportsCuri0062AtEachCall()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu",
            KernelDiagnostics.NativeStacksAvailable);

        Assert.Equal(
            [(Analyzer, 45, 21, 45, 34), (Analyzer, 46, 25, 46, 29), (Analyzer, 47, 21, 47, 25)],
            diagnostics.Ranges(Id, "is a struct member that waits at Gpu.SyncThreads(), so it cannot be called by a "
                                   + "method that runs on the CPU state machine"));
        Assert.Equal([(DiagnosticOrigin.Generator, 43, 24, 43, 42)],
            diagnostics.Ranges(CannotKeepId, "cannot keep the barrier in the struct member 'Slot.Neighbor.get'"));
        Assert.Equal(4, diagnostics.Length);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task StructMemberBarrier_OnCuda_ReportsOnlyTheKernelThatAsksForTheStateMachine()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cuda",
            KernelDiagnostics.NativeStacksAvailable);

        Assert.Equal([(DiagnosticOrigin.Generator, 43, 24, 43, 42)], diagnostics.Ranges(CannotKeepId));
        Assert.Single(diagnostics);
    }

    // Without native stacks the kernel that names no model runs on the state machine, and the one that asks for the
    // stack is CURI0136
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task StructMemberBarrier_WithoutNativeStacks_ReportsTheKernelThatNamesNoModel()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu");

        Assert.Contains((Analyzer, 63, 75, 63, 88), diagnostics.Ranges(Id));
    }

    // Every failure that the generator writes is one that the analyzer reports at the same place
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task StructMemberBarrier_GeneratedSource_StatesEachFailureWhereAnalyzerReportsIt()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu",
            KernelDiagnostics.NativeStacksAvailable);

        var stated = KernelDiagnostics.FindStatedFailures(run);
        Assert.Equal(3, stated.Count);
        Assert.All(stated, static f => Assert.True(f.IsReported, f.Failure));
    }
}
