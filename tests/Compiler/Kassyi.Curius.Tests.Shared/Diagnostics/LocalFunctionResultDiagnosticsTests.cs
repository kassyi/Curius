using System;
using System.Linq;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Local functions that call each other write the result type of each member, as a deduction cannot reach a result
/// that the members return from each other. A result type that has no C++ name (a StackLinq query) is rejected on every
/// dialect instead of being written as a name that the C++ build does not know.
/// </summary>
[Category(TestCategory.Compiler)]
public class LocalFunctionResultDiagnosticsTests
{
    // Line 13: the first member of the group; 14: the second
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MutuallyRecursiveLocalFunctions_ReturningAQuery_AreRejected(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase("Diagnostics/LocalFunctionGroupQueryResult.cu.cs");
        var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), dialect);

        Assert.Equal(
            ["(13,9): CURI0003", "(14,9): CURI0003"],
            KernelDiagnostics.FindStatedFailures(run)
                .Select(static f => f.Failure)
                .OrderBy(static f => f, StringComparer.Ordinal)
                .ToArray());

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);

        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, 13, 9, 13, 111), (DiagnosticOrigin.Analyzer, 14, 9, 14, 111)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id));
    }
}
