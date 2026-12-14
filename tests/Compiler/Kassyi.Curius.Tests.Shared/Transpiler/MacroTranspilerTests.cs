#nullable enable
using System.Threading.Tasks;
using Kassyi.Curius.Tests.Shared.Helpers;
using VerifyXunit;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

public class MacroTranspilerTests : TranspilerTestBase
{
    [Fact]
    [Category(TestCategory.Compiler)]
    [Category(TestCategory.Syntax)]
    public async Task MacroTranspiler_CudaKernelWithMacros_ExpandsMacrosCorrectly()
    {
        await VerifyGeneratorAsync();
    }
}

