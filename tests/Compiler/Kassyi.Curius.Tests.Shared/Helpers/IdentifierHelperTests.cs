using Xunit;
using Kassyi.Curius.Compiler.Marshaling;

namespace Kassyi.Curius.Tests.Shared.Helpers;

public class IdentifierHelperTests
{
    // The artifact files escape the module name as the module context class does, so names that differ only in
    // punctuation (My.Lib, My_Lib) never share a native library or fatbin
    [Theory]
    [InlineData("MyNamespace.MyClass", "Kassyi.Curius.Kernels_MyNamespace_x00002eMyClass")]
    [InlineData("My.Lib", "Kassyi.Curius.Kernels_My_x00002eLib")]
    [InlineData("My_Lib", "Kassyi.Curius.Kernels_My_uLib")]
    [InlineData("NoDotsHere", "Kassyi.Curius.Kernels_NoDotsHere")]
    [InlineData("my-lib", "Kassyi.Curius.Kernels_my_x00002dlib")]
    [InlineData("", "Kassyi.Curius.Kernels_")]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void GetArtifactFileStem_ModuleName_EscapesInjectively(string input, string expected) =>
        Assert.Equal(expected, AotModuleNames.GetArtifactFileStem(input));

    // The module context name is a C# identifier for any assembly name, and two names give two identifiers: ASCII
    // letters and digits stay, '_' becomes _u and any other character _x and six hex digits of its code point
    [Theory]
    [InlineData("Kassyi.Curius.Tests.Cuda", "CuriusModuleContext_Kassyi_x00002eCurius_x00002eTests_x00002eCuda")]
    [InlineData("my-lib", "CuriusModuleContext_my_x00002dlib")]
    [InlineData("1lib", "CuriusModuleContext_1lib")]
    [InlineData("a b+c", "CuriusModuleContext_a_x000020b_x00002bc")]
    [InlineData("a{b}\"c", "CuriusModuleContext_a_x00007bb_x00007d_x000022c")]
    [InlineData("\u00e9t\u00e9", "CuriusModuleContext__x0000e9t_x0000e9")]
    [InlineData("\u65e5\u672c", "CuriusModuleContext__x0065e5_x00672c")]
    [InlineData("\u4e2d\u56fd", "CuriusModuleContext__x004e2d_x0056fd")]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void GetModuleContextName_ModuleName_EscapesInjectively(string input, string expected) =>
        Assert.Equal(expected, AotModuleNames.GetModuleContextName(input));

    // Names that differ only in characters an identifier cannot hold give distinct module context classes (each of
    // them was '_' when every such character was replaced by '_')
    [Theory]
    [InlineData("a-b", "CuriusModuleContext_a_x00002db")]
    [InlineData("a_b", "CuriusModuleContext_a_ub")]
    [InlineData("a.b", "CuriusModuleContext_a_x00002eb")]
    [InlineData("a{b}", "CuriusModuleContext_a_x00007bb_x00007d")]
    [InlineData("a_b_", "CuriusModuleContext_a_ub_u")]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void GetModuleContextName_NamesDifferingInPunctuation_StayDistinct(string input, string expected) =>
        Assert.Equal(expected, AotModuleNames.GetModuleContextName(input));
}
