
namespace Kassyi.Curius.Tests.Shared.Analyzers;

[Category(TestCategory.Compiler)]
public class GpuBigIntExprAnalyzerTests
:  TranspilerTestBase{
    private static readonly GpuBigIntExprAnalyzer s_analyzer = new();

    [Fact]
    public async Task LocalDeclaration_OfGpuBigIntExpr_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/GpuBigIntExpr/LocalDeclaration.cs", s_analyzer)
                               .ReportsDiagnosticsAsync(CuriusDiagnostics.GpuBigIntExprDirectAssignment);
    }

    [Fact]
    public async Task MultipleDeclarations_InSingleStatement_EdgeCase()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer("Analyzers/GpuBigIntExpr/MultipleDeclarations.cs", s_analyzer)
                                                .GetDiagnosticsAsync();
        var count = diagnostics.Count(d => d.Id == CuriusDiagnostics.GpuBigIntExprDirectAssignment.Id);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task BigIntExpr_MalformedSyntax_DoesNotCrash()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/GpuBigIntExpr/MalformedSyntax.cs", s_analyzer)
                               .ReportsErrorsAsync(CuriusDiagnostics.GpuBigIntExprDirectAssignment);
    }

    [Fact]
    public async Task Assignment_ToGpuBigIntExpr_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/GpuBigIntExpr/Assignment.cs", s_analyzer)
                               .ReportsDiagnosticsAsync(CuriusDiagnostics.GpuBigIntExprDirectAssignment);
    }

    [Fact]
    public async Task LegacyNamespace_Declaration_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/GpuBigIntExpr/LegacyNamespace.cs", s_analyzer)
                               .ReportsDiagnosticsAsync(CuriusDiagnostics.GpuBigIntExprDirectAssignment);
    }
}
