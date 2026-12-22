#nullable enable
using Kassyi.Curius.Compiler.Semantics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Tests.Shared.Semantics;

/// <summary>
/// Verifies <see cref="OverflowContext"/> and <see cref="IntegerOperationFacts.IsChecked(IBinaryOperation)"/> (#2265):
/// whether C# runs an operation checked, for the forms that Roslyn does not mark (a remainder, a shift compound
/// assignment, a conversion to or from an enum or a nullable). The innermost <c>checked</c> or <c>unchecked</c> wins,
/// the context is lexical, and the project option is the default.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class OverflowContextTests
{
    private static readonly CSharpCompilation s_plain = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Semantics/OverflowContextForms.cs")
    );

    private static readonly CSharpCompilation s_checkedProject = (CSharpCompilation)s_plain.WithOptions(
        ((CSharpCompilationOptions)s_plain.Options).WithOverflowChecks(true));

    // mutant: OverflowContext.IsChecked returning true for any CheckedExpressionSyntax, UncheckedExpression included
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Plain", false, true)]
    [InlineData("CheckedExpression", true, true)]
    [InlineData("UncheckedExpression", false, false)]
    [InlineData("CheckedBlock", true, true)]
    [InlineData("UncheckedBlock", false, false)]
    [InlineData("UncheckedInsideChecked", false, false)]
    [InlineData("CheckedInsideUnchecked", true, true)]
    [InlineData("UncheckedBlockInsideChecked", false, false)]
    [InlineData("InLambdaOfCheckedBlock", true, true)]
    [InlineData("InLocalFunctionOfCheckedBlock", true, true)]
    public void IsChecked_Remainder_FollowsTheInnermostMarker(string name, bool plainProject, bool checkedProject)
    {
        Assert.Equal(plainProject, IsRemainderChecked(s_plain, name));
        Assert.Equal(checkedProject, IsRemainderChecked(s_checkedProject, name));
    }

    // The context is lexical: Callee is called from a checked block and is not checked itself
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsChecked_MethodCalledFromACheckedBlock_DoesNotInheritTheContext()
    {
        Assert.False(IsRemainderChecked(s_plain, "Callee"));
        Assert.True(IsRemainderChecked(s_checkedProject, "Callee"));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void IsCheckedByDefault_ProjectOption_IsTheOptionOfTheCompilation(bool option, bool expected)
    {
        var compilation = option ? s_checkedProject : s_plain;

        Assert.Equal(expected, OverflowContext.IsCheckedByDefault(compilation));
    }

    // Roslyn marks neither conversion to an enum as checked (IsChecked is false for both), and .NET throws in one
    // mutant: IntegerOperationFacts.IsChecked(IConversionOperation) answering operation.IsChecked only
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("EnumInPlain", false, true)]
    [InlineData("EnumInChecked", true, true)]
    [InlineData("EnumInUnchecked", false, false)]
    public void IsChecked_ConversionToAnEnum_FollowsTheContext(string name, bool plainProject, bool checkedProject)
    {
        Assert.Equal(plainProject, IsConversionChecked(s_plain, name));
        Assert.Equal(checkedProject, IsConversionChecked(s_checkedProject, name));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("EnumToByteInChecked")]
    [InlineData("NullableInChecked")]
    public void IsChecked_ConversionFromAnEnumOrToANullable_IsCheckedInACheckedExpression(string name) =>
        Assert.True(IsConversionChecked(s_plain, name));

    // A shift compound assignment narrows its result to a target narrower than int, and the narrowing throws
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ShiftCompoundInChecked", true)]
    [InlineData("ShiftCompoundInPlain", false)]
    public void IsChecked_ShiftCompoundOfAByte_FollowsTheContext(string name, bool expected)
    {
        var operation = FindCompound(s_plain, name);

        Assert.Equal(expected, IntegerOperationFacts.IsChecked(operation));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsChecked_RemainderCompoundInACheckedBlock_IsChecked() =>
        Assert.True(IntegerOperationFacts.IsChecked(FindCompound(s_plain, "RemainderCompoundInChecked")));

    private static bool IsRemainderChecked(CSharpCompilation compilation, string method)
    {
        var (model, body) = Find(compilation, method);
        var node = body.DescendantNodes()
            .OfType<BinaryExpressionSyntax>()
            .Single(static expression => expression.IsKind(SyntaxKind.ModuloExpression));
        var operation = Assert.IsAssignableFrom<IBinaryOperation>(model.GetOperation(node));

        // The same answer from the node and from the operation, which is what the facts read
        Assert.Equal(OverflowContext.IsChecked(model, node), IntegerOperationFacts.IsChecked(operation));
        return IntegerOperationFacts.IsChecked(operation);
    }

    private static bool IsConversionChecked(CSharpCompilation compilation, string method)
    {
        var (model, body) = Find(compilation, method);
        var node = body.DescendantNodes().OfType<CastExpressionSyntax>().Single();
        var operation = Assert.IsAssignableFrom<IConversionOperation>(model.GetOperation(node));

        return IntegerOperationFacts.IsChecked(operation);
    }

    private static ICompoundAssignmentOperation FindCompound(CSharpCompilation compilation, string method)
    {
        var (model, body) = Find(compilation, method);
        var node = body.DescendantNodes().OfType<AssignmentExpressionSyntax>().Single();

        return Assert.IsAssignableFrom<ICompoundAssignmentOperation>(model.GetOperation(node));
    }

    private static (SemanticModel Model, SyntaxNode Body) Find(CSharpCompilation compilation, string method)
    {
        var tree = compilation.SyntaxTrees.Single();
        var declaration = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == method);

        return (compilation.GetSemanticModel(tree), declaration);
    }
}
