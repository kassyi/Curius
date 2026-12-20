namespace Kassyi.Curius.Tests.Shared.Marshaling;

/// <summary>
/// Verifies the marshaling of a converted struct whose arrays, nested struct or view sit behind an auto-property: the
/// generated code uses such a member as a variable (<c>ref</c>, <c>in</c>, assignment), so the launcher reads and
/// writes it through the host mirror (#2617).
/// </summary>
[Category(TestCategory.Compiler)]
public class AutoPropertyMarshalingTests : TranspilerTestBase
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Marshaling/AutoPropertyMarshalingCases.cs");

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public void AutoPropertyMembers_ConvertedStructs_OutputCompilesOnBothDialects(string dialect)
    {
        var (_, output, diagnostics) = GeneratorTestRunner.RunGenerator(s_source, dialect);

        var errors = diagnostics
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Concat(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error))
            .Select(static d => d.ToString())
            .ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
        Assert.DoesNotContain(diagnostics, static d => d.Id.StartsWith("CURI", StringComparison.Ordinal));
    }
}
