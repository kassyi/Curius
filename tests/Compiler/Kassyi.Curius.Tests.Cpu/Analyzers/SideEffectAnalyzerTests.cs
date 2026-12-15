using System.Threading.Tasks;
using Xunit;
using Kassyi.Curius.Compiler.Diagnostics;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class SideEffectAnalyzerTests : AnalyzerTestBase
{
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public async Task SideEffectAnalyzer_SideEffectFreeKernel_ProducesNoDiagnostics()
    {
        await VerifyAnalyzerFromFileAsync(
            "SideEffectAnalyzer_HappyPath.cs",
            new SideEffectAnalyzer(),
            "SideEffectAnalyzer_HappyPath");
    }

    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public async Task SideEffectAnalyzer_SideEffectViolations_ReportsDiagnostics()
    {
        await VerifyAnalyzerFromFileAsync(
            "SideEffectAnalyzer_SadPath.cs",
            new SideEffectAnalyzer(),
            "SideEffectAnalyzer_SadPath");
    }
}
