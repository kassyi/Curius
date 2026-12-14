namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class GpuKernelAnalyzerTests
:  TranspilerTestBase{
    private static readonly GpuKernelAnalyzer s_analyzer = new();

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CURI-01", "Analyzers/GpuKernel/Foreach_InGpuKernel.cu.cs", "CURI0007")]
    [InlineData("CURI-02", "Analyzers/GpuKernel/LinqQuery_InGpuKernel.cu.cs", "CURI0008")]
    [InlineData("CURI-03", "Analyzers/GpuKernel/ImplicitVar_WithoutSuffix_InGpuKernel.cu.cs", "CURI0009")]
    [InlineData("CURI-19", "Analyzers/ManualEnumeratorSadPath.cs", "CURI0019")]
    [InlineData("SYN-49", "Analyzers/UnsupportedInterlockedOverload.cs", "CURI0109")]
    [InlineData("SYN-68", "Analyzers/UnsupportedMathMethod.cs", "CURI0109")]
    [InlineData("SYN-155", "Analyzers/UnsupportedBitOperationsMethod.cs", "CURI0109")]
    [InlineData("CURI-36", "Analyzers/KernelClassMustBePartial_SadPath.cs", "CURI0036")]
    public async Task GpuKernelAnalyzer_KernelWithErrorConstruct_ReportsTheGivenDiagnostic(
        string featureId,
        string testCasePath,
        string expectedErrorId)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsErrorsAsync(expectedErrorId);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    // Note: CURI-02b uses .cu.txt instead of .cu.cs to prevent SnapshotTestCaseGenerator from picking it up.
    // If it were .cu.cs, the Curius transpiler would attempt to compile the LINQ method syntax (which is invalid in C++),
    // causing a fatal MSVC/nvcc compiler error during the E2E backend tests (Tests.Cpu / Tests.Cuda).
    [InlineData("CURI-02b", "Analyzers/GpuKernel/LinqMethod_InGpuKernel.cu.txt", new[] { "CURI0008", "CURI0008", "CURI0008" })]
    [InlineData("GEN-36", "Analyzers/MacroArgumentSadPath.cs", new[] { "CURI0012", "CURI0006", "CURI0003" })]
    [InlineData("CURI-16", "Analyzers/UnrollHintSadPath.cs", new[] { "CURI0016", "CURI0017" })]
    [InlineData("CURI-32-Sad", "Analyzers/UnrollStaticDeterminism_SadPath.cs", new[] { "CURI0032", "CURI0032", "CURI0032", "CURI0033", "CURI0033" })]
    [InlineData("CURI-30", "Analyzers/SyncGridCooperativeSadPath.cs", new[] { "CURI0030", "CURI0030", "CURI0030", "CURI0030", "CURI0030", "CURI0030", "CURI0030", "CURI0030" })]
    [InlineData("CURI-34-Sad", "Analyzers/ParamsProhibited_SadPath.cs", new[] { "CURI0034", "CURI0034" })]
    public async Task GpuKernelAnalyzer_KernelWithMultipleDiagnostics_ReportsMultipleExpectedDiagnostics(
        string featureId,
        string testCasePath,
        string[] expectedDiagnosticIds)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .ReportsDiagnosticsAsync(expectedDiagnosticIds);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CURI-00", "Analyzers/GpuKernel/ValidSyntax_InGpuKernel.cu.cs")]
    [InlineData("CURI-32-Happy", "Analyzers/UnrollStaticDeterminism_HappyPath.cs")]
    [InlineData("CURI-34-Happy", "Analyzers/ParamsProhibited_HappyPath.cs")]
    public async Task GpuKernelAnalyzer_ValidKernelConstruct_HasNoErrors(string featureId, string testCasePath)
    {
        await GeneratorTestRunner.TestAnalyzer(testCasePath, s_analyzer)
                               .HasNoErrorsAsync();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UserDefinedGpuMacros_CustomMacroMethods_AreNotValidatedAsGpuMacros()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer("Analyzers/GpuKernel/LookalikeGpuMacros_InGpuKernel.cu.cs", s_analyzer)
                                                 .GetDiagnosticsAsync();

        Assert.DoesNotContain(diagnostics, d => d.Id == CuriusDiagnostics.MacroArgumentMustBeConstant.Id);
        Assert.DoesNotContain(diagnostics, d => d.Id == CuriusDiagnostics.InlinePtxArgumentMustBeStringLiteral.Id);
        Assert.DoesNotContain(diagnostics, d => d.Id == CuriusDiagnostics.SyncGridRequiresCooperativeKernel.Id);
        Assert.DoesNotContain(diagnostics, d => d.Id == CuriusDiagnostics.UnrollFactorMustBeNonNegativeConstant.Id);
        Assert.DoesNotContain(diagnostics, d => d.Id == CuriusDiagnostics.UnrollHintMustPrecedeLoop.Id);
    }

    // The type of an operator, of an accessor and of a struct, generic or inside a partial class, is reported; so is
    // the class around an extension block (a block cannot be partial); the partial forms are not
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task EnclosingTypesMustBePartial_MembersAndStructShapes_ReportsCURI0036AtIdentifierSpan()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/EnclosingTypeMustBePartial_Members_SadPath.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Where(d => d.Id == CuriusDiagnostics.KernelClassMustBePartial.Id)
            .OrderBy(d => d.Location.GetLineSpan().StartLinePosition.Line)
            .Select(d =>
            {
                var span = d.Location.GetLineSpan();
                return (
                    span.StartLinePosition.Line,
                    span.StartLinePosition.Character,
                    span.EndLinePosition.Line,
                    span.EndLinePosition.Character,
                    d.GetMessage());
            })
            .ToArray();

        const string Format = "The type '{0}' that contains or encloses GPU code must be declared partial to support source generation of contexts and launch methods.";
        Assert.Equal(
        [
            (5, 13, 5, 36, string.Format(Format, "NonPartialOperatorClass")),
            (11, 13, 11, 36, string.Format(Format, "NonPartialAccessorClass")),
            (21, 20, 21, 40, string.Format(Format, "NonPartialExtensions")),
            (31, 14, 31, 37, string.Format(Format, "NonPartialGenericStruct")),
            (39, 18, 39, 39, string.Format(Format, "NonPartialInnerStruct")),
        ], actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task EnclosingTypesMustBePartial_NonPartialOuterTypes_ReportsCURI0036AtIdentifierSpan()
    {
        const string ExpectedMessageFormat =
            "The type '{0}' that contains or encloses GPU code must be declared partial to support source generation of contexts and launch methods.";

        var diagnostics = await GeneratorTestRunner.TestAnalyzer("Analyzers/EnclosingTypeMustBePartial_SadPath.cs", s_analyzer)
                                                 .GetDiagnosticsAsync();
        var actual = diagnostics
            .Where(d => d.Id == CuriusDiagnostics.KernelClassMustBePartial.Id)
            .OrderBy(d => d.Location.GetLineSpan().StartLinePosition.Line)
            .Select(d =>
            {
                var span = d.Location.GetLineSpan();
                return (
                    span.StartLinePosition.Line,
                    span.StartLinePosition.Character,
                    span.EndLinePosition.Line,
                    span.EndLinePosition.Character,
                    d.GetMessage());
            })
            .ToArray();

        // OuterOfTwoClasses is reported once; the partial structs are not reported
        Assert.Equal(
        [
            (4, 13, 4, 33, string.Format(ExpectedMessageFormat, "OuterNonPartialClass")),
            (6, 18, 6, 39, string.Format(ExpectedMessageFormat, "OuterNonPartialStruct")),
            (18, 14, 18, 35, string.Format(ExpectedMessageFormat, "OuterNonPartialRecord")),
            (28, 14, 28, 30, string.Format(ExpectedMessageFormat, "DeviceOnlyStruct")),
            (35, 13, 35, 30, string.Format(ExpectedMessageFormat, "OuterOfTwoClasses")),
            (58, 14, 58, 36, string.Format(ExpectedMessageFormat, "NonPartialKernelRecord")),
            (66, 21, 66, 43, string.Format(ExpectedMessageFormat, "DeviceOnlyRecordStruct")),
        ], actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task TranspilerFailureCheck_NoDepthLimit_ReportsOnlyOtherDiagnosticWithoutThrowingAD0001()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer("Analyzers/IteratorInlineDepth_SadPath.cs", s_analyzer)
                                                 .GetDiagnosticsAsync();

        Assert.DoesNotContain(diagnostics, static d => d.Id == "AD0001");

        var actual = diagnostics
            .Select(static d =>
            {
                var span = d.Location.GetLineSpan().Span;
                return (
                    d.Id,
                    span.Start.Line + 1,
                    span.Start.Character + 1,
                    span.End.Line + 1,
                    span.End.Character + 1);
            })
            .OrderBy(static d => d.Item2)
            .ThenBy(static d => d.Item3)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                (CuriusDiagnostics.StringNotSupported.Id, 159, 9, 159, 12)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void SupportedDiagnostics_ReportedDescriptors_CoversEveryReportedDiagnostic()
    {
        var supportedIds = s_analyzer.SupportedDiagnostics
            .Select(static d => d.Id)
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(CuriusDiagnostics.Reported);
        foreach (var descriptor in CuriusDiagnostics.Reported)
        {
            Assert.Contains(descriptor.Id, supportedIds);
        }
    }
}
