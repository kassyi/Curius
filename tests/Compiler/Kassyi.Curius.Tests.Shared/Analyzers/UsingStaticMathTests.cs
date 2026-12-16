using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class UsingStaticMathTests : TranspilerTestBase
{
    private static readonly GpuKernelAnalyzer s_analyzer = new();

    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingStaticMath_DirectCall_ReportsCuri0109Once()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer("Analyzers/UsingStaticMath/UsingStaticMathDirectCallKernels.cu.cs", s_analyzer)
                                                 .GetDiagnosticsAsync();
        var diag = Assert.Single(diagnostics);
        Assert.Equal(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, diag.Id);
    }

    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public async Task ExplicitMath_MemberAccessCall_ReportsCuri0109Once()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer("Analyzers/UsingStaticMath/ExplicitMathMemberAccessKernels.cu.cs", s_analyzer)
                                                 .GetDiagnosticsAsync();
        var diag = Assert.Single(diagnostics);
        Assert.Equal(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, diag.Id);
    }
}
