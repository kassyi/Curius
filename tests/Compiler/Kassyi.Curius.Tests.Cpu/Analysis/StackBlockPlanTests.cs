#nullable enable
using Kassyi.Curius.Compiler.Lowering;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tests.Shared.Analysis;

// Where the CPU state machine keeps a stackalloc block (StackBlockPlan), one method of Cases/StackBlockPlanCases.cs per
// way to use the local. A block that wrongly stays on the stack is dead memory after the barrier, with no diagnostic
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class StackBlockPlanTests
{
    private static readonly Lazy<(SemanticModel Model, SyntaxNode Root)> s_cases = new(ReadCases);

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("InState", 7)]
    [InlineData("ReadAfterSplit", 2)]
    [InlineData("Escaping", 23)]
    public void Create_EveryUseOfTheLocal_PutsTheBlockWhereItsClassSays(string place, int count)
    {
        var (model, root) = s_cases.Value;
        var methods = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == place)
            .Members.OfType<MethodDeclarationSyntax>()
            .Where(static method => method.Body?.DescendantNodes().OfType<StackAllocArrayCreationExpressionSyntax>().Any() == true)
            .ToArray();
        var wrong = methods
            .Select(method => (method.Identifier.ValueText, Place: PlaceOf(method, model)))
            .Where(found => found.Place != place)
            .ToArray();

        Assert.Equal(count, methods.Length);
        Assert.Empty(wrong);
    }

    private static string PlaceOf(MethodDeclarationSyntax method, SemanticModel model)
    {
        var body = Assert.IsType<BlockSyntax>(method.Body);
        var plan = StackBlockPlan.Create(body, model, AddressExposure.FindLocals(body, model));
        var declarator = body.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Single(static variable => variable.Identifier.ValueText == "s");
        var local = model.GetDeclaredSymbol(declarator);
        Assert.NotNull(local);
        return (plan.InState.Contains(local), plan.Escaping.Contains(local)) switch
        {
            (true, false) => "InState",
            (false, true) => "Escaping",
            (false, false) => "ReadAfterSplit",
            _ => "both"
        };
    }

    private static (SemanticModel Model, SyntaxNode Root) ReadCases()
    {
        var compilation = RoslynTestUtility.CreateCompilation(File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Analysis", "Cases", "StackBlockPlanCases.cs")));
        var tree = compilation.SyntaxTrees.Single(static t =>
            t.ToString().Contains("namespace StackBlockPlanCases", StringComparison.Ordinal));
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        return (compilation.GetSemanticModel(tree), tree.GetRoot());
    }
}
