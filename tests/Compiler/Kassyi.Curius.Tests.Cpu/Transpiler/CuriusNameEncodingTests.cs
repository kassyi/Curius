using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Naming;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>Verifies that renamed identifiers decode back to their C# names.</summary>
public class CuriusNameEncodingTests
{
    [Theory]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("__curius_id_3_template", "template")]
    [InlineData("__curius_id_12_x1", "x1")]
    [InlineData("__curius_id_template", "template")]
    [InlineData("__curius_mb_Length", "Length")]
    [InlineData("__curius_bf_Scale", "Scale.field")]
    [InlineData("__curius_id_0__Value", "_Value")]
    [InlineData("__curius_id__Value", "_Value")]
    public void TryDecode_RenamedIdentifier_ReturnsCSharpName(string identifier, string expected)
    {
        Assert.True(CuriusNameEncoding.TryDecode(identifier, out var name));
        Assert.Equal(expected, name);
    }

    [Theory]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    [InlineData("__curius_ctx")]
    [InlineData("__curius_id_")]
    [InlineData("__curius_mb_")]
    [InlineData("__curius_bf_")]
    [InlineData("__curius_gi_")]
    [InlineData("__curius_gi_Scale__Run")]
    [InlineData("__curius_gi_Scale_g1_bSystem__Int32")]
    [InlineData("data")]
    [InlineData("")]
    public void TryDecode_OtherIdentifier_ReturnsFalse(string identifier)
    {
        Assert.False(CuriusNameEncoding.TryDecode(identifier, out var name));
        Assert.Equal(string.Empty, name);
    }

    // What the demangle mode prints for a log that names generic instances: the entry point of a kernel instance, a
    // device function instance and the closed copy of the kernel on the host.
    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void DecodeText_GenericInstances_ReplacesThemWithTheirTypeArguments()
    {
        const string Log = "fault in __curius_k_App__Kernels__Scale_g1_bSystem__Int32_e called from " +
                           "__curius_fn_App__Outer_g1_bApp__Vec_e__Kernels__Map_g1_bSystem__Single_r1_e_o2 " +
                           "(__curius_gi_Scale_g1_bSystem__Int32_e)";

        Assert.Equal("fault in App.Kernels.Scale<System.Int32> called from " +
                     "App.Outer<App.Vec>.Kernels.Map<System.Single[]>#2 (Scale<System.Int32>)",
            CuriusNameEncoding.DecodeText(Log));
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void DecodeText_PartialIdentifierMatches_ReplacesOnlyWholeRenamedIdentifiers()
    {
        const string Generated =
            "int __curius_id_0_data = item.__curius_mb_Length; __curius_ctx->__curius_id_4_union = a__curius_id_1_b;";

        Assert.Equal("int data = item.Length; __curius_ctx->union = a__curius_id_1_b;",
            CuriusNameEncoding.DecodeText(Generated));
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void DescribeRenamedIdentifiers_MultipleOccurrences_ListsEachIdentifierOnce()
    {
        const string NvccOutput =
            "error: identifier \"__curius_id_0_data\" is undefined\nerror: \"__curius_id_0_data\" redefined; see __curius_mb_register";

        Assert.Equal("__curius_id_0_data = data, __curius_mb_register = register",
            CuriusNameEncoding.DescribeRenamedIdentifiers(NvccOutput));
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void DescribeRenamedIdentifiers_WithoutRenamedIdentifiers_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, CuriusNameEncoding.DescribeRenamedIdentifiers("error C2065: 'x': undeclared"));
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void DecodeText_WithSymbolMap_DecodesShortenedAndStandardIdentifiers()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["__curius_ty_VeryLongType_h0123456789"] = "VeryLongType"
        };

        const string Log = "error: in __curius_ty_VeryLongType_h0123456789 and __curius_id_0_data";
        var decoded = CuriusNameEncoding.DecodeText(Log, map);

        Assert.Equal("error: in VeryLongType and data", decoded);
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void ParseSymbolFile_MismatchedHash_ThrowsInvalidOperationException()
    {
        const string CsymContent = """
            {"curius_symbols":"0123456789abcdef","dialect":"Cuda"}
            {"cpp":"__curius_id_0_data","kind":"id","cs":"data","symbols":"0123456789abcdef","dialect":"Cuda"}
            """;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            CuriusNameEncoding.ParseSymbolFile(CsymContent, expectedHash: "fedcba9876543210"));

        Assert.Contains("Symbol file hash '0123456789abcdef' does not match source hash 'fedcba9876543210'.", ex.Message);
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void ParseSymbolFile_HeaderlessFileWithExpectedHash_ThrowsInvalidOperationException()
    {
        // The per-line "symbols" value matches the expected hash, but only the header counts.
        const string CsymContent = """
            {"cpp":"__curius_id_0_data","kind":"id","cs":"data","symbols":"0123456789abcdef","dialect":"Cuda"}
            """;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            CuriusNameEncoding.ParseSymbolFile(CsymContent, expectedHash: "0123456789abcdef"));

        Assert.Contains("missing a matching 'curius_symbols' hash header", ex.Message);
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void ParseErrorSitesFromSymbolFile_HeaderlessFileWithExpectedHash_ThrowsInvalidOperationException()
    {
        const string CsymContent = """
            {"error_site":"1","file":"A.cs","line":"2","column":"3","member":"M","message":"m","symbols":"0123456789abcdef"}
            """;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            CuriusNameEncoding.ParseErrorSitesFromSymbolFile(CsymContent, expectedHash: "0123456789abcdef"));

        Assert.Contains("missing a matching 'curius_symbols' hash header", ex.Message);
    }

    // The module context class and the module field name the module escaped injectively, and the demangle tool turns
    // them back into the module name, for every character an assembly or module name may hold
    [Theory]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Kassyi.Curius.Benchmarks")]
    [InlineData("Kassyi.Curius.Tests.Cuda")]
    [InlineData("a_b_")]
    [InlineData("my-lib")]
    [InlineData("a{b}\"c")]
    [InlineData("été")]
    [InlineData("日本")]
    [InlineData("🚀")]
    [InlineData("1lib")]
    public void ModuleNames_EncodedThenDecoded_GiveTheModuleNameBack(string moduleName)
    {
        AssertModuleNamesRoundTrip(moduleName);
    }

    // The empty name (a [CudaImport] module named "") and lone UTF-16 surrogates, which the encoder escapes as their
    // code unit, decode as well; a surrogate pair stays one code point
    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void ModuleNames_EmptyOrLoneSurrogates_GiveTheModuleNameBack()
    {
        Assert.Equal("CuriusModuleContext_", CuriusNameEncoding.GetModuleContextName(""));
        Assert.Equal("CuriusModuleContext__x00d800", CuriusNameEncoding.GetModuleContextName("\uD800"));
        Assert.Equal("CuriusModuleContext_a_x00dc00b", CuriusNameEncoding.GetModuleContextName("a\uDC00b"));
        Assert.Equal("CuriusModuleContext__x01f680", CuriusNameEncoding.GetModuleContextName("🚀"));
        foreach (var moduleName in (string[])["", "\uD800", "a\uDC00b", "\uDC00\uD800", "\uD800x\uDBFF"])
        {
            AssertModuleNamesRoundTrip(moduleName);
        }
    }

    private static void AssertModuleNamesRoundTrip(string moduleName)
    {
        var contextName = CuriusNameEncoding.GetModuleContextName(moduleName);
        var fieldName = AotModuleNames.GetModuleFieldName(moduleName);

        Assert.True(SyntaxFacts.IsValidIdentifier(contextName), contextName);
        Assert.True(CuriusNameEncoding.TryDecode(contextName, out var decodedContext));
        Assert.Equal($"CuriusModuleContext({moduleName})", decodedContext);
        Assert.True(SyntaxFacts.IsValidIdentifier(fieldName), fieldName);
        Assert.True(CuriusNameEncoding.TryDecode(fieldName, out var decodedField));
        Assert.Equal($"__curius_module({moduleName})", decodedField);
    }

    [Fact]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void DecodeText_ModuleContextAndModuleField_ReplacesThemWithTheModuleName()
    {
        const string Log = "CS0103: CuriusModuleContext_Kassyi_x00002eCurius_x00002eBenchmarks.GetOrLoadModule(); " +
            "__curius_module__x00002e_x00002fk_x00002efatbin.Value; MyCuriusModuleContext_a stays";
        const string Expected = "CS0103: CuriusModuleContext(Kassyi.Curius.Benchmarks).GetOrLoadModule(); " +
            "__curius_module(./k.fatbin).Value; MyCuriusModuleContext_a stays";

        Assert.Equal(Expected, CuriusNameEncoding.DecodeText(Log));
        Assert.Equal(Expected, CuriusNameEncoding.DecodeText(Log, new Dictionary<string, string>()));
    }

    // A name in the replacing spelling of earlier versions ('_' for '.') is not an escaped name and stays as it is;
    // neither is a surrogate pair escaped as two code units, which would be a second spelling of the pair
    [Theory]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CuriusModuleContext__x00d83d_x00de80")]
    [InlineData("CuriusModuleContext_Kassyi_Curius_Benchmarks")]
    [InlineData("CuriusModuleContext_a_x00002")]
    [InlineData("CuriusModuleContext__x000041")]
    public void TryDecode_NotAnEscapedModuleName_ReturnsFalse(string identifier)
    {
        Assert.False(CuriusNameEncoding.TryDecode(identifier, out var name));
        Assert.Equal(string.Empty, name);
    }
}
