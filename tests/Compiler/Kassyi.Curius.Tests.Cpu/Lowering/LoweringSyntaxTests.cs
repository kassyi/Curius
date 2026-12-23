#nullable enable
using System.Linq;
using Kassyi.Curius.Compiler.Lowering;
using Kassyi.Curius.Compiler.Transpiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Lowering;

/// <summary>
/// The statements and uses of a reference that a lowering pass declares: the marks that the transpiler reads to write
/// a reference that has no symbol (<see cref="RefLocals.IsCompilerMade"/>) and the span that gives it its type.
/// </summary>
[Category(TestCategory.Compiler)]
public class LoweringSyntaxTests
{
    private static LocalDeclarationStatementSyntax Declare(bool isReadOnly)
    {
        var origin = SyntaxFactory.ParseExpression("values[index]");
        var location = SyntaxFactory.ParseExpression("values[index]");
        return LoweringSyntax.DeclareReference("__curius_ref_0", location, origin, compilation: null, isReadOnly);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DeclareReference_Location_MarksTheDeclaratorAsCompilerMadeReference(bool isReadOnly)
    {
        var declarator = Declare(isReadOnly).Declaration.Variables.Single();

        Assert.True(RefLocals.IsCompilerMade(declarator));
        Assert.Equal("__curius_ref_0", declarator.Identifier.ValueText);
        Assert.IsType<RefExpressionSyntax>(declarator.Initializer?.Value);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DeclareReference_Location_RecordsTheSpanThatGivesTheTypeOnTheDeclarator()
    {
        var declarator = Declare(isReadOnly: false).Declaration.Variables.Single();

        Assert.True(declarator.HasAnnotations(LoweringAnnotations.SpilledTypeSpanAnnotationKind));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DeclareReference_ReadOnlyFlag_ChoosesRefReadonlyVar(bool isReadOnly)
    {
        var type = Assert.IsType<RefTypeSyntax>(Declare(isReadOnly).Declaration.Type);

        Assert.Equal(isReadOnly, type.ReadOnlyKeyword.IsKind(SyntaxKind.ReadOnlyKeyword));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceTo_Origin_MarksTheUseAndRecordsTheSpan()
    {
        var origin = SyntaxFactory.ParseExpression("values[index]");

        var use = LoweringSyntax.ReferenceTo("__curius_ref_0", origin, compilation: null);

        Assert.True(RefLocals.IsCompilerMade(use));
        Assert.True(use.HasAnnotations(LoweringAnnotations.SpilledTypeSpanAnnotationKind));
        Assert.Equal("__curius_ref_0", use.Identifier.ValueText);
    }
}
