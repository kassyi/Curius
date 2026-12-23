namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>Verifies that the managed C# written for a comparison with user parentheses compiles.</summary>
[Category(TestCategory.Compiler)]
public class ManagedParenthesizedComparisonDiagnosticsTests
{
    private static readonly string s_source =
        RoslynTestUtility.ReadTestCase("Analyzers/ManagedParenthesizedComparisonForms.cu.cs");

    // Parentheses the user wrote stay where removing them changes how the line reads: a < (b).C, d > (e) is two
    // comparisons, not a generic call
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_ParenthesizedMemberInAComparisonArgumentList_WritesNoCompilerError()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cpu");

        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }
}
