#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Compiler.Diagnostics.Kernel;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// A deconstruction into the setter of a variable that a call selects by reference has no lowering that binds its
/// target before a split in the value: the analyzer rejects it (CURI0062) and the generator must leave it as it is, as
/// a generator that throws drops the output of every kernel of the compilation (CS8785).
/// </summary>
[Category(TestCategory.Compiler)]
public class DeconstructionTargetFailClosedTests
{
    private static readonly string s_source =
        RoslynTestUtility.ReadTestCase("Lowering/DeconstructionSetterTargetKernels.cu.cs");

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzer_SetterTargetOfACallWithASplitValue_ReportsCURI0062()
    {
        var firstLineOfKernel = CSharpSyntaxTree.ParseText(s_source).GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First(static method => method.Identifier.ValueText.Contains("ActiveMaskKernel", StringComparison.Ordinal))
            .Identifier.GetLocation().GetLineSpan().StartLinePosition.Line;

        var diagnostics = await GeneratorTestRunner.GetAnalyzerDiagnosticsAsync(
            s_source, new BarrierUsageAnalyzer(), "Cpu");

        Assert.Contains(diagnostics, d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id &&
                                          d.Location.GetLineSpan().StartLinePosition.Line > firstLineOfKernel);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generator_SetterTargetOfACallWithASplitValue_DoesNotThrow(string dialect)
    {
        // The .cu.cs file name is what makes the generator transpile the kernels
        var compilation = RoslynTestUtility.CreateCompilationAt("DeconstructionSetterTargetKernels.cu.cs", s_source);
        var (driver, _, diagnostics) = GeneratorTestRunner.RunGenerator(compilation, dialect);
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Contains(result.GeneratedSources, static source =>
            source.SourceText.ToString().Contains("ShuffleValueKernel", StringComparison.Ordinal));
        // A lowering that throws is caught per kernel and written as an #error line: the run itself does not fail
        Assert.DoesNotContain(result.GeneratedSources, static source =>
            source.SourceText.ToString().Contains("Internal Compiler Error", StringComparison.Ordinal));
    }
}
