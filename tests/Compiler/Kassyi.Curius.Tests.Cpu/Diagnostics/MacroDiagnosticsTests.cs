using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The analyzer reports the misuse of a <c>Gpu</c> macro once, at the argument or call; the generator reports none of
/// them (S-46, #461).
/// </summary>
[Category(TestCategory.Compiler)]
public class MacroDiagnosticsTests
{
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ForUnrollVariableCount_NonConstantArgument_ReportsCuri0012AtArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Analyzers/MacroArgumentSadPath.cs", dialect);

        Assert.Equal([(Analyzer, 14, 26, 14, 31)], diagnostics.Ranges(CuriusDiagnostics.MacroArgumentMustBeConstant.Id));
        // The transpiler used to report the whole call as CURI0003
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "ForUnroll"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SyncGridWithoutLambda_NonLambdaArgument_ReportsCuri0003AtArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Analyzers/MacroArgumentSadPath.cs", dialect);

        Assert.Equal(
            [(Analyzer, 25, 22, 25, 27)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "Gpu.SyncGrid"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnrollHint_InvalidFactor_ReportsCuri0016AndCuri0017Once(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Analyzers/UnrollHintSadPath.cs", dialect);

        Assert.Equal([(Analyzer, 11, 9, 11, 26)], diagnostics.Ranges(CuriusDiagnostics.UnrollHintMustPrecedeLoop.Id));
        Assert.Equal(
            [(Analyzer, 15, 25, 15, 27)],
            diagnostics.Ranges(CuriusDiagnostics.UnrollFactorMustBeNonNegativeConstant.Id));
    }

    // Loop macro bodies with and without a context, and an unroll hint inside a switch section
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task SupportedMacroForms_ValidSyntax_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/SupportedMacroAndArrayForms.cu.cs", dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.MacroLambdaRequiresParameter.Id));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.MacroArgumentMustBeConstant.Id));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnrollHintMustPrecedeLoop.Id));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnrollFactorMustBeNonNegativeConstant.Id));
    }

    // A loop macro body without a loop variable does not bind to the macro (CS1593), so nothing reports CURI0011
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task LoopMacroLambda_ParameterlessLambda_IsNotMacroCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/MacroLambdaWithoutParameter.cu.cs", dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.MacroLambdaRequiresParameter.Id));
    }

    // A return in the body ends the kernel in the generated code, not the iteration. Only the sad kernels report: the
    // lists hold every report of the case, so the kernels that keep to the rules are checked as well
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReturnInLoopMacroBody_ReturnStatement_ReportsCuri0003AtReturn(string dialect)
    {
        var diagnostics =
            await KernelDiagnostics.RunTestCaseAsync("Diagnostics/MacroLoopBodyRestrictions.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 32, 25, 32, 32), (Analyzer, 55, 25, 55, 32)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "return in a Gpu.ForUnroll body"));
        Assert.Equal(
            [(Analyzer, 43, 25, 43, 32), (Analyzer, 68, 25, 68, 32)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "return in a Gpu.GridStrideLoop body"));
    }

    // The loop variable is replaced by the iteration index in the generated code, which cannot be assigned
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AssignmentToLoopVariable_MutatingIterationVariable_ReportsCuri0003AtWrite(string dialect)
    {
        var diagnostics =
            await KernelDiagnostics.RunTestCaseAsync("Diagnostics/MacroLoopBodyRestrictions.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 80, 13, 80, 18),
                (Analyzer, 81, 13, 81, 19),
                (Analyzer, 82, 13, 82, 16),
                (Analyzer, 83, 13, 83, 16),
                (Analyzer, 84, 18, 84, 23),
                (Analyzer, 85, 19, 85, 24),
                (Analyzer, 86, 13, 86, 34)
            ],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "assignment to the Gpu.ForUnroll loop variable 'i'"));
        Assert.Equal(
            [(Analyzer, 97, 13, 97, 19)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "assignment to the Gpu.GridStrideLoop loop variable 'i'"));
    }

    // An in argument or an address would be the address of the iteration index
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReferenceToLoopVariable_PassingIterationVariableByRef_ReportsCuri0003AtReference(string dialect)
    {
        var diagnostics =
            await KernelDiagnostics.RunTestCaseAsync("Diagnostics/MacroLoopBodyRestrictions.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 108, 31, 108, 35), (Analyzer, 109, 28, 109, 30)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "reference to the Gpu.ForUnroll loop variable 'i'"));
        Assert.Equal(
            [(Analyzer, 119, 31, 119, 35)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "reference to the Gpu.GridStrideLoop loop variable 'i'"));
    }

    // i.Inc() of 'static void Inc(this ref int x)' changes the loop variable without a keyword at the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReceiverOfExtension_LoopVariableByReference_ReportsCuri0003AtUse(string dialect)
    {
        var diagnostics =
            await KernelDiagnostics.RunTestCaseAsync("Diagnostics/MacroLoopVariableReceivers.cu.cs", dialect);

        Assert.Equal(
            [
                (Analyzer, 32, 13, 32, 18),
                (Analyzer, 33, 13, 33, 20),
                (Analyzer, 34, 40, 34, 45),
                (Analyzer, 35, 13, 35, 19)
            ],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "assignment to the Gpu.ForUnroll loop variable 'i'"));
        Assert.Equal(
            [(Analyzer, 39, 13, 39, 18)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "assignment to the Gpu.GridStrideLoop loop variable 'i'"));
        Assert.Equal(
            [(Analyzer, 48, 25, 48, 30)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "reference to the Gpu.ForUnroll loop variable 'i'"));
    }

    // Named arguments in another order than the parameters: each check reads the argument its parameter receives
    // (#1260)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReorderedNamedArguments_NamedParameters_ReportsAtArgumentOfParameter(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/MacroNamedArguments.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 13, 30, 13, 31)],
            diagnostics.Ranges(CuriusDiagnostics.MacroArgumentMustBeConstant.Id));
        Assert.Equal(
            [(Analyzer, 22, 25, 22, 32)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "return in a Gpu.ForUnroll body"));
        Assert.Equal(
            [(Analyzer, 33, 13, 33, 19)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "assignment to the Gpu.GridStrideLoop loop variable 'i'"));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.MacroLambdaRequiresParameter.Id));
    }
}
