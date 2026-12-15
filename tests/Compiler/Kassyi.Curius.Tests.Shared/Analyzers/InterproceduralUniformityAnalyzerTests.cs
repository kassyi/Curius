#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// A device function whose barrier depends on an argument is reported where it is called (#446-1); a barrier in a body
/// that the CPU dialects do not split is CURI0037; a divergent barrier is an error (CURI0037) only when thread 0 and
/// thread 1 of a block (block 0 and block 1 for a grid barrier) certainly take different sides, a warning (CURI0083)
/// otherwise.
/// </summary>
[Category(TestCategory.Compiler)]
public class InterproceduralUniformityAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DivergentBarriers_InterproceduralCalls_ReportsExpectedSeveritiesAndSpans()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/InterproceduralUniformityKernels.cu.cs");

        var error = CuriusDiagnostics.DivergentBarrierProhibited.Id;
        var warning = CuriusDiagnostics.LaunchDependentDivergentBarrier.Id;

        // 35-37: calls whose callee diverges on the argument (37 two calls deep). 68 / 69: a callee that leaves early,
        // followed by a barrier. 82 / 86 / 91: GridStrideLoop, SingleThread and local function bodies, the only errors.
        // 112: a thread-variant branch inside a ForUnroll body. 126-146 and 158-173 (grid barriers): every divergent
        // branch is a warning, whatever its form
        Assert.Equal(
            [
                (warning, 35, 9, 35, 34),
                (warning, 36, 9, 36, 38),
                (warning, 37, 9, 37, 35),
                (warning, 68, 9, 68, 20),
                (warning, 69, 9, 69, 28),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 71, 9, 71, 20),
                (error, 82, 13, 82, 30),
                (error, 86, 13, 86, 30),
                (error, 91, 13, 91, 30),
                (warning, 112, 17, 112, 34),
                (warning, 126, 13, 126, 30),
                (warning, 131, 13, 131, 30),
                (warning, 136, 13, 136, 30),
                (warning, 141, 13, 141, 30),
                (warning, 146, 13, 146, 30),
                (warning, 158, 13, 158, 27),
                (warning, 163, 13, 163, 27),
                (warning, 168, 13, 168, 27),
                (warning, 173, 13, 173, 27)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LaunchDependentDivergentBarrier_BlockCondition_ReportsWarning()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/InterproceduralUniformityKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var warnings = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.LaunchDependentDivergentBarrier.Id)
            .ToList();
        Assert.Equal(15, warnings.Count);
        Assert.All(warnings, static d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalFunctionResults_BodyExpressions_FollowBodyExpressions()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/LocalFunctionVarianceKernels.cu.cs");

        var exit = CuriusDiagnostics.BarrierAfterDivergentExit.Id;

        // 15 / 33 / 52: a lane that a local function returns, or leaves in an out or ref argument. 75: a constant that
        // it returns under a thread-variant branch. 90: a thread-variant local it reads. 104: a thread-variant argument
        // it returns (its barrier at 106, as later barriers follow). Each is reported as the control at 134 that reads
        // the lane directly; nothing at 109 and 120, where it returns or copies a uniform argument
        Assert.Equal(
            [
                (exit, 15, 13, 15, 22),
                (exit, 33, 13, 33, 22),
                (exit, 52, 13, 52, 22),
                (exit, 75, 13, 75, 24),
                (exit, 90, 13, 90, 24),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 106, 13, 106, 30),
                (exit, 134, 13, 134, 22)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateResults_ThreadVariantTargets_ReportLikeTheDirectLane()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/DelegateVarianceKernels.cu.cs");

        var warning = CuriusDiagnostics.LaunchDependentDivergentBarrier.Id;

        // 19: a lambda that returns the lane. 31: the same lambda deciding an early exit. 49: a local function
        // converted to a delegate, called through Invoke. 64: a lambda that leaves the lane in an out argument. 81: a
        // device function that calls the delegate it receives. 95: the control, the lane read directly
        Assert.Equal(
            [
                (warning, 19, 13, 19, 30),
                (CuriusDiagnostics.BarrierAfterDivergentExit.Id, 31, 13, 31, 25),
                (warning, 49, 13, 49, 30),
                (warning, 64, 13, 64, 30),
                (warning, 81, 13, 81, 30),
                (warning, 95, 13, 95, 30)
            ],
            actual);
    }

    // The line of the barrier CURI0083 is reported at, 0 when nothing is reported
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ExpressionGetterKernel", 37)]
    [InlineData("BlockGetterKernel", 51)]
    [InlineData("IndexerGetterKernel", 65)]
    [InlineData("MemberKernel", 79)]
    [InlineData("UniformGetterKernel", 0)]
    [InlineData("VariantReceiverKernel", 110)]
    [InlineData("DirectConditionKernel", 124)]
    [InlineData("DeviceFunctionMemberKernel", 148)]
    [InlineData("BinaryOperatorKernel", 188)]
    [InlineData("StructOperatorKernel", 205)]
    [InlineData("UnaryOperatorKernel", 220)]
    [InlineData("ConversionKernel", 236)]
    [InlineData("ConstructorKernel", 251)]
    [InlineData("ReceiverWriteKernel", 267)]
    [InlineData("ReceiverWriteMemberReadKernel", 282)]
    [InlineData("UniformReceiverWriteKernel", 0)]
    [InlineData("IncrementOperatorKernel", 354)]
    [InlineData("CompoundOperatorKernel", 370)]
    [InlineData("UniformOperatorKernel", 0)]
    [InlineData("UniformConstructorKernel", 0)]
    public async Task StructMembers_PerThreadResult_ReportTheBarrier(string kernel, int barrierLine)
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/PropertyVarianceKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Where(d => IsInMethod(d, kernel))
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .ToList();

        (string, int, int, int, int)[] expected = barrierLine == 0
            ? []
            : [(CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, barrierLine, 13, barrierLine, 30)];
        Assert.Equal(expected, actual);
    }

    private static bool IsInMethod(Diagnostic diagnostic, string method) =>
        diagnostic.Location.SourceTree?.GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Any(m => m.Identifier.ValueText == method && m.Span.Contains(diagnostic.Location.SourceSpan)) == true;

    // The line of the barrier CURI0083 is reported at in each kernel of LambdaOperandKernels, 0 when nothing is reported
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("LaneInLambdaKernel", 18)]
    [InlineData("CapturedLaneKernel", 33)]
    [InlineData("DeviceFunctionLambdaKernel", 52)]
    [InlineData("UniformLambdaKernel", 0)]
    [InlineData("DirectLaneKernel", 81)]
    [InlineData("NestedLambdaUniformKernel", 0)]
    [InlineData("NestedLambdaLaneKernel", 115)]
    [InlineData("BlockBodyUniformKernel", 0)]
    [InlineData("BlockBodyLaneKernel", 154)]
    public async Task LambdaOperands_CapturedOrReadLanes_ReachTheCallResult(string kernel, int barrierLine)
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/LambdaOperandKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Where(d => IsInMethod(d, kernel))
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Where(static d => d.Id == CuriusDiagnostics.LaunchDependentDivergentBarrier.Id)
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .ToList();

        (string, int, int, int, int)[] expected = barrierLine == 0
            ? []
            : [(CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, barrierLine, 13, barrierLine, 30)];
        Assert.Equal(expected, actual);
    }

    private static async Task<IReadOnlyList<(string Id, int StartLine, int StartCol, int EndLine, int EndCol)>>
        RunAsync(string relativeTestCasePath)
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer(relativeTestCasePath, s_analyzer)
            .GetDiagnosticsAsync();

        return diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToList();
    }
}
