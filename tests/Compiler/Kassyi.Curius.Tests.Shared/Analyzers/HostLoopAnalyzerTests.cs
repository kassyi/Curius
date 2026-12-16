namespace Kassyi.Curius.Tests.Shared.Analyzers;

using Kassyi.Curius.Compiler.Diagnostics;
using System.Threading.Tasks;
using Xunit;
using Kassyi.Curius.Tests.Shared.Helpers;

public class HostLoopAnalyzerTests : TranspilerTestBase
{
    private static readonly HostLoopAnalyzer s_analyzer = new();

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CURI-10", "Analyzers/HostLoop/AutoAllocateReturnInLoop_HostSide.cs", "CURI0015")]
    [InlineData("CURI-10", "Analyzers/HostLoop/DeconstructionLoop_SadPath.cs", "CURI0015")]
    public async Task HostLoopAnalyzer_HostLoopConstruct_ReportsExpectedWarning(
        string featureId,
        string testCasePath,
        string expectedErrorId)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsDiagnosticsAsync(expectedErrorId);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("CURI-10", "Analyzers/HostLoop/AutoAllocateReturn_SafePath.cs")]
    public async Task HostLoopAnalyzer_ValidLoop_ReportsNoWarnings(string featureId, string testCasePath)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }
}

