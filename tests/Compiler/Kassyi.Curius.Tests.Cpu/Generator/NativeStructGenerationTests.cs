
namespace Kassyi.Curius.Tests.Shared.Generator;

public class NativeStructGenerationTests
{
    [Fact]
    [Category(TestCategory.Syntax)]
    public async Task NativeStructGeneration_ArrayFieldsAndNestedStructs_EmitsMatchingCppStructs()
    {
        var testConfig = GeneratorTestRunner.TestGenerator("Analyzers/NativeStructGeneration.cs");

        // 0. Verify that generator execution and compilation produced no errors
        await testConfig.HasNoErrorsAsync();

        var driver = await testConfig.GetDriverAsync();
        Assert.NotNull(driver);

        var runResult = driver.GetRunResult();
        var generatedSources = runResult.GeneratedTrees.Select(t => t.ToString()).ToList();
        var allCode = string.Join("\n", generatedSources);

        // 1. Check native struct declaration and layout for ChildStruct where float[] is replaced by CuriusArrayProxy
        Assert.Contains(
            "[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Explicit, Size = 24)]",
            allCode.WithCSharpNames());
        Assert.Contains("struct Kassyi.Curius.Tests.GeneratorTestCode.ChildStruct", allCode.WithCSharpNames());
        Assert.Contains("global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy Values;", allCode.WithCSharpNames());
        Assert.Contains("int Scale;", allCode.WithCSharpNames());

        // 2. Check native struct declaration for ParentStruct with nested native struct
        Assert.Contains("struct Kassyi.Curius.Tests.GeneratorTestCode.ParentStruct", allCode.WithCSharpNames());
        Assert.Contains("Kassyi.Curius.Tests.GeneratorTestCode.ChildStruct Child;", allCode.WithCSharpNames());
        Assert.Contains("global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy ExtraBuffer;", allCode.WithCSharpNames());

        // 3. Check native struct declaration for StructWithArrayOfStructs where ChildStruct[] is replaced by CuriusArrayProxy
        Assert.Contains("struct Kassyi.Curius.Tests.GeneratorTestCode.StructWithArrayOfStructs", allCode.WithCSharpNames());
        Assert.Contains("global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy Children;", allCode.WithCSharpNames());

        // 4. Verify Marshal and Unmarshal helper methods exist for the structs
        Assert.Contains("Marshal_ChildStruct", allCode.WithCSharpNames());
        Assert.Contains("Unmarshal_ChildStruct", allCode.WithCSharpNames());
        Assert.Contains("Marshal_ParentStruct", allCode.WithCSharpNames());
        Assert.Contains("Unmarshal_ParentStruct", allCode.WithCSharpNames());

        // 5. Verify packed struct (now emitted explicitly following CUDA ABI rules)
        Assert.Contains("[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Explicit, Size = 18)]", allCode.WithCSharpNames());
        Assert.Contains("struct Kassyi.Curius.Tests.GeneratorTestCode.PackedShadowStruct", allCode.WithCSharpNames());
        Assert.Contains("global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy Data;", allCode.WithCSharpNames());
        Assert.Contains("global::System.Byte Flag;", allCode.WithCSharpNames());
    }
}
