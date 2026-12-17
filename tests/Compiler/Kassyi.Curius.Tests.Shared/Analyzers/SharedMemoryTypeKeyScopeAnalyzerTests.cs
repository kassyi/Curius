using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class SharedMemoryTypeKeyScopeAnalyzerTests : TranspilerTestBase
{
    private const string OutsideScope = "Analyzers/SharedMemoryTypeKeyScope/TypeKeyedUseOutsideScopeKernels.cu.cs";
    private const string InScope = "Analyzers/SharedMemoryTypeKeyScope/TypeKeyedUseInScopeKernels.cu.cs";

    private static readonly SharedMemoryTypeKeyScopeAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task TypeKeyedUses_OutsideTheScopeOfTheirClosedStruct_ReportCURI0128()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(OutsideScope, s_analyzer)
                                                   .WithDialect("Cpu")
                                                   .GetDiagnosticsAsync();

        // The other closed type in a getter, a method, a member named alone in a device function, another struct's
        // getter, an
        // initializer in a method, and a deconstruction and an initializer of two closed types
        Assert.Equal(7, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Equal("CURI0128", diagnostic.Id));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task TypeKeyedUses_InTheScopeOfTheirClosedStruct_HaveNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer(InScope, s_analyzer)
                               .WithDialect("Cpu")
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task TypeKeyedUses_CudaOnlyProject_HaveNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer(OutsideScope, s_analyzer).ReportsNoDiagnosticsAsync();
    }
}
