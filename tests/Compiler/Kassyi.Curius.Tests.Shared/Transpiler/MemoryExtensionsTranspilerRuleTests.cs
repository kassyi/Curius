#nullable enable
using System.Threading.Tasks;
using Kassyi.Curius.Tests.Shared.Helpers;
using VerifyXunit;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

public class MemoryExtensionsTranspilerRuleTests : TranspilerTestBase
{
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public async Task MemoryExtensionsTranspilerRule_SpanSortExecution_TranspilesToThrust()
    {
        await VerifyGeneratorAsync();
    }
}
