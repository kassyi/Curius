#nullable enable
using System.Threading.Tasks;
using Kassyi.Curius.Tests.Shared.Helpers;
using VerifyXunit;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

public class GpuMacroTranspilerRuleTests : TranspilerTestBase
{
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public async Task GpuMacroTranspilerRule_UnsupportedMacroUsage_ReportsDiagnostic()
    {
        await VerifyGeneratorAsync();
    }
}
