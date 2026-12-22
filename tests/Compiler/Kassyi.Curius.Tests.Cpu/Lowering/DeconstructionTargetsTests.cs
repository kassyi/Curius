#nullable enable
using System.Linq;
using Kassyi.Curius.Compiler.Lowering;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Lowering;

/// <summary>
/// The kind that <see cref="DeconstructionTargets.Classify"/> gives to each form of a deconstruction target, one row
/// per form of <c>Lowering/DeconstructionTargetCases.cs</c>: the first target of the deconstruction of the method.
/// </summary>
[Category(TestCategory.Compiler)]
public class DeconstructionTargetsTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Lowering/DeconstructionTargetCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LocalTarget")]
    [InlineData("ParameterTarget")]
    [InlineData("RefParameterTarget")]
    [InlineData("DiscardTarget")]
    [InlineData("DeclarationTarget")]
    [InlineData("ParenthesizedLocalTarget")]
    [InlineData("NullForgivingTarget")]
    [InlineData("RefLocalTarget")]
    [InlineData("FieldOfLocalTarget")]
    [InlineData("StaticFieldTarget")]
    [InlineData("PropertyOfLocalTarget")]
    public void Classify_TargetWithNothingToEvaluate_IsInPlace(string method) =>
        Assert.Equal(DeconstructionTargetKind.InPlace, ClassifyFirstTarget(method));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ArrayElementTarget")]
    [InlineData("FieldOfArrayElementTarget")]
    [InlineData("PropertyOfArrayElementTarget")]
    [InlineData("IndexerOfLocalTarget")]
    [InlineData("InlineArrayElementTarget")]
    [InlineData("PointerIndirectionTarget")]
    [InlineData("PointerElementTarget")]
    [InlineData("PointerMemberTarget")]
    public void Classify_TargetSelectedByValues_IsValueParts(string method) =>
        Assert.Equal(DeconstructionTargetKind.ValueParts, ClassifyFirstTarget(method));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("SpanElementTarget")]
    [InlineData("FieldOfSpanElementTarget")]
    [InlineData("RefCallTarget")]
    [InlineData("FieldOfRefCallTarget")]
    [InlineData("RefConditionalTarget")]
    [InlineData("RefPropertyNameTarget")]
    [InlineData("RefPropertyMemberTarget")]
    public void Classify_VariableSelectedByAReference_IsReference(string method) =>
        Assert.Equal(DeconstructionTargetKind.Reference, ClassifyFirstTarget(method));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("SetterOfRefCallTarget")]
    [InlineData("IndexerOfRefCallTarget")]
    [InlineData("SetterOfSpanElementTarget")]
    public void Classify_SetterOfAVariableSelectedByAReference_IsSetterOfReference(string method) =>
        Assert.Equal(DeconstructionTargetKind.SetterOfReference, ClassifyFirstTarget(method));

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Classify_ExpressionThatIsNoTarget_IsUnknown()
    {
        var (assignment, model) = GetAssignment("LocalTarget");
        var value = ((TupleExpressionSyntax)assignment.Right).Arguments[0].Expression;

        Assert.Equal(DeconstructionTargetKind.Unknown, DeconstructionTargets.Classify(value, model));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LocalTarget")]
    [InlineData("ArrayElementTarget")]
    [InlineData("SpanElementTarget")]
    [InlineData("RefCallTarget")]
    [InlineData("NestedTuple")]
    [InlineData("SetterOfRefCallTarget")]
    [InlineData("CoalesceOfAField")]
    [InlineData("AssignmentOfATupleLiteral")]
    [InlineData("AssignmentOfAUserDefinedAnd")]
    public void BindsBeforeValue_AssignmentTheBinderHandles_IsTrue(string method)
    {
        var (assignment, model) = GetAssignment(method);

        Assert.True(DeconstructionTargets.BindsBeforeValue(assignment, model));
    }

    // The split pass of the IR orders the two plain assignments, and ??= of a computed property is CURI0003
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("AssignmentOfABoolAnd")]
    [InlineData("CompoundAssignment")]
    [InlineData("CoalesceOfAComputedProperty")]
    public void BindsBeforeValue_AssignmentThatAnotherPassOrdersOrRejects_IsFalse(string method)
    {
        var (assignment, model) = GetAssignment(method);

        Assert.False(DeconstructionTargets.BindsBeforeValue(assignment, model));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Classify_TupleOfTargets_IsNestedAndItsLeavesAreFlattened()
    {
        var (targets, model) = GetTargets("NestedTuple");

        Assert.Equal(
            (DeconstructionTargetKind.Nested, 3),
            (DeconstructionTargets.Classify(targets.Arguments[0].Expression, model),
                DeconstructionTargets.Leaves(targets).Length)
        );
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Leaves_NestedTuple_AreInTheOrderEvaluated()
    {
        var (targets, _) = GetTargets("NestedTuple");

        Assert.Equal(
            ["a", "b", "x"],
            DeconstructionTargets.Leaves(targets)
                .Select(static leaf => ((IdentifierNameSyntax)leaf).Identifier.ValueText)
        );
    }

    private static DeconstructionTargetKind ClassifyFirstTarget(string method)
    {
        var (targets, model) = GetTargets(method);
        return DeconstructionTargets.Classify(DeconstructionTargets.Leaves(targets)[0], model);
    }

    private static (TupleExpressionSyntax Targets, SemanticModel Model) GetTargets(string method)
    {
        var (assignment, model) = GetAssignment(method);
        return ((TupleExpressionSyntax)assignment.Left, model);
    }

    private static (AssignmentExpressionSyntax Assignment, SemanticModel Model) GetAssignment(string method)
    {
        var (tree, declaration) = s_compilation.SyntaxTrees
            .SelectMany(static t => t.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => (t, m)))
            .First(entry => entry.m.Identifier.ValueText == method);
        var assignment = declaration.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Last(static a => a.Left is TupleExpressionSyntax || a.Parent is ArrowExpressionClauseSyntax);
        return (assignment, s_compilation.GetSemanticModel(tree));
    }
}
