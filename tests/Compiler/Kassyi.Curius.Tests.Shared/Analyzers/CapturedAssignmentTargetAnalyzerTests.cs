#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// CURI0083 follows an assignment whose value branches (a conditional, a switch expression, <c>??=</c>, an object
/// initializer, a <c>with</c> expression) to the variable it writes: the control flow graph captures the target before
/// the branches, and the write goes through the capture.
/// </summary>
[Category(TestCategory.Compiler)]
public class CapturedAssignmentTargetAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    private const string KernelFile = "Analyzers/BarrierUsage/CapturedAssignmentTargetKernels.cu.cs";

    // The complete list of the file: a kernel that is not named here reports nothing. 28 conditional, 46 the same in a
    // loop, 60 ??=, 74 switch expression, 88 compound, 103 tuple, 117 field of a struct, 135 object initializer in a
    // loop, 153 with in a loop, 168 / 187 / 206 the alias of one of two arrays, 225 a region that only some threads
    // reach, 241 a ref conditional target, 320 an element (followed before), 349 ??= that keeps a per-thread old value,
    // 386 a ref local rebound in a loop and written after it, 407 one that may name a per-thread variable after the loop,
    // 438 the result of a with expression, 471 a call on the variable that a ref conditional names.
    // Not reported: 256 a value that the second assignment replaces, 271 uniform values, 290 an initializer with a
    // uniform value, 306 an array the alias cannot reach, 334 the element of another array, ??= on a uniform value,
    // the operand of a with expression, a call on the copy that a conditional or a switch expression chooses
    // mutant: UniformityWriteTargets.CollectCapture that always returns false, a weak update (OverwrittenAssignKernel is reported)
    // mutant: UniformityWriteTargets.IsCopy that always returns false (WithLeavesOperandKernel and CallOnChosenCopyKernel are reported)
    // mutant: UniformityWriteTargets.CollectCapture that adds no symbol (AssignInDivergentRegionKernel is not reported)
    // mutant: MemoryUniformity.AddAssignment without the captured variable (AliasAssignInLoopKernel is not reported)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CapturedAssignmentTargets_BranchingValue_ReportsEveryDivergentRead()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(KernelFile, s_analyzer).GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 28, 13, 28, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 46, 13, 46, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 60, 13, 60, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 74, 13, 74, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 88, 13, 88, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 103, 13, 103, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 117, 13, 117, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 135, 13, 135, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 153, 13, 153, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 168, 13, 168, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 187, 13, 187, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 206, 13, 206, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 225, 13, 225, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 241, 13, 241, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 320, 13, 320, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 349, 13, 349, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 386, 13, 386, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 407, 13, 407, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 438, 13, 438, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 471, 13, 471, 30)
            ],
            actual);
    }

    // The kernels that write the same value in every thread, or that a read cannot reach, are not reported
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("OverwrittenAssignKernel")]
    [InlineData("UniformAssignKernel")]
    [InlineData("UniformStructInitializerKernel")]
    [InlineData("UnrelatedArrayKernel")]
    [InlineData("ElementAssignOtherArrayKernel")]
    [InlineData("UniformCoalesceAssignKernel")]
    [InlineData("WithLeavesOperandKernel")]
    [InlineData("CallOnChosenCopyKernel")]
    public async Task CapturedAssignmentTargets_SameValueInEveryThread_ReportsNothing(string kernel)
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(KernelFile, s_analyzer).GetDiagnosticsAsync();

        var inKernel = diagnostics.Where(d => IsInMethod(d, kernel)).ToList();

        Assert.Empty(inKernel);
    }

    private static bool IsInMethod(Diagnostic diagnostic, string method) =>
        diagnostic.Location.SourceTree?.GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Any(m => m.Identifier.ValueText == method && m.Span.Contains(diagnostic.Location.SourceSpan)) == true;
}
