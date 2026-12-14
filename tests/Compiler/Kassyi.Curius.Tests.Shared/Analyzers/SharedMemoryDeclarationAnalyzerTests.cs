using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class SharedMemoryDeclarationAnalyzerTests : TranspilerTestBase
{
    private static readonly SharedMemoryDeclarationAnalyzer s_analyzer = new();

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("SharedMemorySameLineKernels.cu.cs")]
    [InlineData("SharedMemorySameLineOverloadKernels.cu.cs")]
    public async Task SharedMemoryDeclarations_MultipleOnOneLine_ReportsCURI0063(string testCase)
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/SharedMemoryDeclaration/" + testCase, s_analyzer)
                               .ReportsDiagnosticsAsync("CURI0063");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task SharedMemoryDeclarations_DistinctKeys_HasNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/SharedMemoryDeclaration/SharedMemoryDistinctKeyKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }
}
