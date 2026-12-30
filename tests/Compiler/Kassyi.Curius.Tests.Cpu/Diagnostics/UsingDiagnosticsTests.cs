using System.Globalization;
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

    // Lines 32, 44 and 57: a pattern variable, and a switch expression in front of the split, in a kernel and in a
    // device function. The lowering reports each one too: csc drops the diagnostics of the analyzer when a declaration
    // of the compilation has an error. LaterInitializerKernel is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierInInitializer_OrderCannotBeKept_ReportsCuri0003AtSplit(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/UsingSplitInitializer.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 32, 92, 32, 99),
                (DiagnosticOrigin.Generator, 32, 92, 32, 99),
                (Analyzer, 44, 67, 44, 74),
                (DiagnosticOrigin.Generator, 44, 67, 44, 74),
                (Analyzer, 57, 67, 57, 74),
                (DiagnosticOrigin.Generator, 57, 67, 57, 74)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "barrier in the scope of a using"));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.InternalCompilerError.Id));
    }

    // Line 117: DeclarationOnStateMachine asks for the state machine, which cannot keep the order of the declaration.
    // DeclarationOnStacks (line 132) is the same without the model: it runs on stacks and is not reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingDeclaration_OrderCannotBeKeptOnTheStateMachine_ReportsCuri0062AtSplit()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/UsingSplitInitializer.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu",
            new Dictionary<string, string> { ["build_property.CuriusNativeStacksAvailable"] = "true" });

        // mutant: UnsplitPoints without IrSplitLoweringPass.UnorderedUsingSplits -> nothing is reported, and the call
        // runs before the switch expression
        var ranges = run.Generator
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Generator, d))
            .ToImmutableArray()
            .Ranges(CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);
        Assert.Contains((DiagnosticOrigin.Generator, 117, 68, 117, 75), ranges);
        Assert.DoesNotContain(ranges, static range => range.Item2 >= 120);
    }

    // OtherMethodOnStateMachine: its using is in order, but a device function that it calls is not, so the report is at
    // the kernel. OrderedOnStateMachine calls no such function and is not reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingDeclaration_DeviceFunctionOutOfOrder_ReportsCuri0136AtKernel()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/UsingSplitInitializer.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu",
            new Dictionary<string, string> { ["build_property.CuriusNativeStacksAvailable"] = "true" });

        // mutant: StateMachineKeeping.FindOutOfOrder empty -> nothing is reported
        var messages = run.Generator
            .Where(static d => d.Id == CuriusDiagnostics.CpuStateMachineCannotKeepKernel.Id)
            .Select(static d => d.GetMessage(CultureInfo.InvariantCulture))
            .ToList();
        Assert.Single(messages, static m =>
            m.Contains("OtherMethodOnStateMachine", StringComparison.Ordinal) &&
            m.Contains("the call of 'Wait'", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, static m => m.Contains("OrderedOnStateMachine", StringComparison.Ordinal));
    }

    // UsingInSwitchWithWhen: the state machine does not flatten a switch with a when clause, which is reported at its
    // label. The using in its section adds no error to that
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingWithASplit_InASwitchWithAWhenClause_LeavesNoErrorInTheOutput()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/UsingSplitInitializer.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");

        // mutant: UsingAcrossStates.IsFlattened true for every switch -> CURI0048
        Assert.Contains(run.Analyzer, static d => d.Id == CuriusDiagnostics.UnsupportedSyntax.Id &&
            d.GetMessage(CultureInfo.InvariantCulture).Contains("CasePatternSwitchLabel", StringComparison.Ordinal));
        Assert.DoesNotContain(run.Generator, static d => d.Id == CuriusDiagnostics.InternalCompilerError.Id);
        Assert.DoesNotContain(run.Output.GetDiagnostics(), static d => d.Id == "CS0103");
    }
}
