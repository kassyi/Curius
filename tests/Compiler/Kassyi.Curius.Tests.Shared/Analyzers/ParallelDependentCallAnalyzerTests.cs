namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class ParallelDependentCallAnalyzerTests : TranspilerTestBase
{
    private static readonly ParallelDependentCallAnalyzer s_analyzer = new();

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CURI-35-Sad", "Analyzers/ParallelDependentCall_SadPath.cu.txt", new[] { "CURI0035", "CURI0035", "CURI0035", "CURI0035", "CURI0035" })]
    public async Task ParallelDependentCallAnalyzer_DependentCallsInParallelLoop_ReportsMultipleDiagnostics(
        string featureId,
        string testCasePath,
        string[] expectedDiagnosticIds)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsDiagnosticsAsync(expectedDiagnosticIds);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("CURI-35-Happy", "Analyzers/ParallelDependentCall_HappyPath.cu.txt")]
    public async Task ParallelDependentCallAnalyzer_IndependentCallsInParallelLoop_HasNoErrors(
        string featureId,
        string testCasePath)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .HasNoErrorsAsync();
    }
}
