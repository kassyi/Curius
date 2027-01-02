#nullable enable
using System.Collections.Generic;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cpu.Generator;

/// <summary>
/// The nested classes that hold the managed copies of a type with a static constructor compile without a diagnostic of
/// their own: a derived type hides the one of its base, and the copies and the methods that forward to them keep the
/// parameter attributes that C# reads.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class GeneratedCopyWarningTests
{
    [Theory]
    [InlineData("Cpu", null)]
    [InlineData("Cpu", "Stack")]
    [InlineData("Cuda", null)]
    [Scenario(TestScenario.Boundary)]
    public void GeneratedFiles_CopiesInNestedClasses_CompileWithoutDiagnostics(string dialect, string? barrierModel)
    {
        var options = barrierModel is null
            ? null
            : new Dictionary<string, string> { ["build_property.CuriusManagedBarrierModel"] = barrierModel };
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Generators/GeneratedCopyWarningCases.cs"));
        var (driver, output, _) = GeneratorTestRunner.RunGenerator(compilation, dialect, options);

        var result = driver.GetRunResult().Results.Single();
        Assert.Null(result.Exception);

        // The check would pass on nothing without the copies
        var text = string.Concat(result.GeneratedSources.Select(static s => s.SourceText));
        foreach (var function in new[]
                 {
                     "ParameterAttributes__Read", "ParameterAttributes__ReadOmits", "ParameterAttributes__Pick",
                     "HolderBase__OfBase", "HolderDerived__OfDerived", "IHolderBase__OfBase", "IHolderDerived__OfDerived"
                 })
        {
            Assert.Contains($"__curius_holder_public.__curius_managed_GeneratedCopyWarningCases__{function}(", text,
                StringComparison.Ordinal);
        }

        var generated = result.GeneratedSources.Select(static s => s.SyntaxTree).ToHashSet();
        Assert.Empty(output.GetDiagnostics()
            .Where(d => d.Severity >= DiagnosticSeverity.Warning && !d.IsSuppressed &&
                        d.Location.SourceTree is { } tree && generated.Contains(tree)));
    }
}
