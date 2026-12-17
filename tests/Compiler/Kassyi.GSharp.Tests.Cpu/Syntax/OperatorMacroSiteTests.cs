using System.Linq;
using Kassyi.GSharp.Compiler;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// The site that an operator macro is expanded at (<see cref="OperatorMacroSite"/>): which statements and nodes the
/// forms of it hold, on the methods of <c>TestCases/Transpiler/OperatorMacroSiteCases.cs</c>.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class OperatorMacroSiteTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Transpiler/OperatorMacroSiteCases.cs")
    );

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FromAssignment_AssignmentStatement_HoldsTheStatementTheTargetAndTheValue()
    {
        var (assignment, _) = Find<AssignmentExpressionSyntax>("StatementAssignment");

        var site = OperatorMacroSite.FromAssignment(assignment);

        Assert.NotNull(site);
        Assert.Same(assignment.Parent, site.Value.Statement);
        Assert.Same(assignment, site.Value.Node);
        Assert.Same(assignment.Left, site.Value.Target);
        Assert.Same(assignment.Right, site.Value.Value);
        Assert.Null(site.Value.DeclaredLocal);
    }

    // c = d = a + b: the inner assignment is the value of the outer one, not a statement of its own
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FromAssignment_AssignmentInsideAnAssignment_IsNoSite()
    {
        var (assignment, _) = Find<AssignmentExpressionSyntax>("ChainedAssignment", last: true);

        Assert.Null(OperatorMacroSite.FromAssignment(assignment));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FromDeclarator_DeclarationWithInitializer_HoldsTheDeclaredLocalAndNoTarget()
    {
        var (declarator, model) = Find<VariableDeclaratorSyntax>("DeclarationWithInitializer");

        var site = OperatorMacroSite.FromDeclarator(declarator, model);

        Assert.NotNull(site);
        Assert.IsType<LocalDeclarationStatementSyntax>(site.Value.Statement);
        Assert.Same(declarator, site.Value.Node);
        Assert.Null(site.Value.Target);
        Assert.Equal("c", site.Value.DeclaredLocal?.Name);
        Assert.Same(declarator.Initializer?.Value, site.Value.Value);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FromDeclarator_DeclarationWithoutInitializer_IsNoSite()
    {
        var (declarator, model) = Find<VariableDeclaratorSyntax>("DeclarationWithoutInitializer");

        Assert.Null(OperatorMacroSite.FromDeclarator(declarator, model));
    }

    // The initializer of a for statement is no local declaration statement
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FromDeclarator_ForInitializer_IsNoSite()
    {
        var (declarator, model) = Find<VariableDeclaratorSyntax>("ForInitializer");

        Assert.Null(OperatorMacroSite.FromDeclarator(declarator, model));
    }

    // A using declaration is a local declaration statement: the position gate, not the site, rules it out
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FromDeclarator_UsingDeclaration_IsASite()
    {
        var (declarator, model) = Find<VariableDeclaratorSyntax>("UsingDeclaration");

        Assert.NotNull(OperatorMacroSite.FromDeclarator(declarator, model));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_AssignmentAndDeclarator_ChoosesTheirFactory()
    {
        var (assignment, model) = Find<AssignmentExpressionSyntax>("StatementAssignment");
        var (declarator, _) = Find<VariableDeclaratorSyntax>("DeclarationWithInitializer");

        Assert.Null(OperatorMacroSite.Of(assignment, model)?.DeclaredLocal);
        Assert.NotNull(OperatorMacroSite.Of(declarator, model)?.DeclaredLocal);
        Assert.Null(OperatorMacroSite.Of(assignment.Left, model));
    }

    private static (T Node, SemanticModel Model) Find<T>(string method, bool last = false)
        where T : SyntaxNode
    {
        var tree = s_compilation.SyntaxTrees.Single();
        var nodes = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == method)
            .DescendantNodes()
            .OfType<T>();
        return (last ? nodes.Last() : nodes.First(), s_compilation.GetSemanticModel(tree));
    }
}
