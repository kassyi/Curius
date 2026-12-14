
namespace Kassyi.Curius.Tests.Shared.Analyzers.Rules;

[Category(TestCategory.Compiler)]
public class LinqNotSupportedRuleTests
:  TranspilerTestBase{

    [Fact]
    public void Validate_CURI02_ReportsDiagnostic_OnQueryExpression()
    {
        // Arrange
        var rule = LinqNotSupportedRule.Instance;
        var (model, method) = RoslynTestUtility.GetLocalMethodContext(nameof(Dummy_CURI02), "Invalid");
        var node = method.DeclaringSyntaxReferences[0].GetSyntax().DescendantNodes().OfType<QueryExpressionSyntax>().First();
        
        var reportedDiagnostics = new List<Diagnostic>();
        var context = new ValidationContext(model, method, reportedDiagnostics.Add);

        // Act
        rule.Analyze(node, ref context);

        // Assert
        var diagnostic = Assert.Single(reportedDiagnostics);
        Assert.Equal(CuriusDiagnostics.LinqNotSupported.Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }


}

class Dummy_CURI02 { 
    public void Valid(System.Collections.Generic.IEnumerable<int> items) {
        foreach(var item in items) { }
    }

    public void Invalid(System.Collections.Generic.IEnumerable<int> items) {
        var x = from i in items select i;
    }
}

