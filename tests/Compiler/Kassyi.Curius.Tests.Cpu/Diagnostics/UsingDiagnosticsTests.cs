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
    // device function. Line 179: a constructor in front of the split. The lowering reports each one too: csc drops the
    // diagnostics of the analyzer when a declaration of the compilation has an error. LaterInitializerKernel is not
    // reported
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
                (DiagnosticOrigin.Generator, 57, 67, 57, 74),
                (Analyzer, 179, 74, 179, 81),
                (DiagnosticOrigin.Generator, 179, 74, 179, 81)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "barrier in the scope of a using"));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.InternalCompilerError.Id));
    }

    // Line 117: DeclarationOnStateMachine asks for the state machine, which cannot keep a later initializer after a
    // barrier in a nested block. DeclarationOnStacks (line 124) is the same without the model and runs on stacks.
    // The kernels after it, with an operand whose order is only not known, are accepted
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingDeclaration_OrderCannotBeKeptOnTheStateMachine_ReportsCuri0062AtSplit()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/UsingSplitInitializer.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu",
            new Dictionary<string, string> { ["build_property.CuriusNativeStacksAvailable"] = "true" });

        // mutant: UsingSplitOrder.FindUnkept with every later initializer -> the later kernels are reported
        var ranges = run.Generator
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Generator, d))
            .ToImmutableArray()
            .Ranges(CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);
        Assert.Contains((DiagnosticOrigin.Generator, 117, 68, 117, 75), ranges);
        Assert.DoesNotContain(ranges, static range => range.Item2 >= 124);
    }

    // PatternVariableOnStateMachine asks for the state machine; PatternVariableOnStacks is the same without the model
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingDeclaration_WaitReadsAPatternVariableOnTheStateMachine_ReportsCuri0062AtSplit()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/UsingSplitPattern.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu",
            new Dictionary<string, string> { ["build_property.CuriusNativeStacksAvailable"] = "true" });

        // mutant: UsingSplitOrder.FindUnkept without the pattern variables -> only CS0103 in the generated code
        Assert.Equal(
            [(DiagnosticOrigin.Generator, 29, 81, 29, 88)],
            run.Generator
                .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Generator, d))
                .ToImmutableArray()
                .Ranges(CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id));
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
