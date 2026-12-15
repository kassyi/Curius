
namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class GeneratorSadPathTests
:  TranspilerTestBase{
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("SYN-17", "Analyzers/UnresolvedTargetTypedNew.cs", "CS8754")]
    [InlineData("SYN-03", "Analyzers/DuplicateOutVar.cs", "CS0128")]
    public async Task Generator_InvalidKernel_ReportsTheGivenDiagnostic(
        string featureId,
        string testCasePath,
        string expectedErrorId)
    {
        await GeneratorTestRunner.TestGenerator(testCasePath)
                               .ReportsErrorsAsync(expectedErrorId);
    }

    // The analyzer reports these; the generator reports none of them (S-46)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("SYN-13", "Analyzers/DynamicStackAllocSadPath.cs", "CURI0003")]
    [InlineData("SYN-04", "Analyzers/GpuKernel/ReferenceNullCoalescing_InGpuKernel.cu.cs", "CURI0002")]
    [InlineData("CURI-01", "Analyzers/GpuKernel/StringTernary_InGpuKernel.cu.cs", "CURI0002")]
    [InlineData("GEN-52", "Analyzers/InvalidMappingSadPath.cs", "CURI0001")]
    // A struct field of a reference type other than an array (the generated code no longer states it as #error)
    [InlineData("GEN-33", "Analyzers/UnsupportedStructFieldsSadPath.cs", "CURI0078")]
    // An object creation inside parentheses is found as well
    [InlineData("SYN-91_92", "Analyzers/InvalidParenthesesSadPath.cs", "CURI0001")]
    public async Task Analyzer_InvalidKernel_ReportsTheGivenDiagnostic(
        string featureId,
        string testCasePath,
        string expectedErrorId)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(testCasePath, DialectName);

        Assert.Contains(diagnostics, d => d.Id == expectedErrorId && d.Origin == DiagnosticOrigin.Analyzer);
        Assert.DoesNotContain(diagnostics, d => d.Id == expectedErrorId && d.Origin == DiagnosticOrigin.Generator);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("SYN-01", "Analyzers/GpuKernel/NonExhaustiveSwitch_InGpuKernel.cu.cs", "CS8509")]
    public async Task Generator_InvalidConstruct_ReportsExpectedDiagnostic(
        string featureId,
        string testCasePath,
        string expectedDiagnosticId)
    {
        await GeneratorTestRunner.TestGenerator(testCasePath)
                               .ReportsDiagnosticsAsync(expectedDiagnosticId);
    }

    // The IDs in order of position, with their reporter
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("SYN-08", "Analyzers/DelegateEscapeSadPath.cs", new[] { "CURI0065 Analyzer", "CURI0001 Analyzer" })]
    [InlineData("SYN-01", "Analyzers/GpuKernel/UnsupportedSwitch_InGpuKernel.cu.cs", new[] { "CURI0003 Analyzer", "CURI0003 Analyzer" })]
    public async Task Analyzer_MultipleInvalidConstructs_ReportsMultipleExpectedErrors(
        string featureId,
        string testCasePath,
        string[] expected)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(testCasePath, DialectName);

        Assert.Equal(
            expected,
            diagnostics
                .Where(static d => d.Id.StartsWith("CURI", StringComparison.Ordinal) && d.Id != CuriusDiagnostics.KernelClassMustBePartial.Id)
                .Select(static d => $"{d.Id} {d.Origin}"));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("GEN-29", "Analyzers/DynamicSharedMemorySadPath.cs")]
    [InlineData("SYN-90", "Analyzers/UnsupportedMethodInStructInit.cs")]
    [InlineData("GEN-17", "Analyzers/RefOutReassignmentSadPath.cs")]
    public async Task Generator_ValidConstruct_HasNoErrors(string featureId, string testCasePath)
    {
        await GeneratorTestRunner.TestGenerator(testCasePath)
                               .HasNoErrorsAsync();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalFunctionCapture_CapturedVariablesInKernel_ReportsExpectedDiagnostic()
    {
        await GeneratorTestRunner.TestGenerator("Analyzers/LocalFunctionCaptureSadPath.cs")
                               .ReportsErrorsAsync("CS8421");
    }
}
