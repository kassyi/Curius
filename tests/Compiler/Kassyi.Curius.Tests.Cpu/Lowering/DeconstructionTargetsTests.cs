#nullable enable
using System.Linq;
using Kassyi.Curius.Compiler.Lowering;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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
    [InlineData("NullForgivingLocalTarget")]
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
    [InlineData("NullForgivingArrayElementTarget")]
    [InlineData("ParenthesizedNullForgivingArrayElementTarget")]
    [InlineData("NullForgivingParenthesizedArrayElementTarget")]
    [InlineData("NullForgivingFieldOfArrayElementTarget")]
    [InlineData("FieldOfNullForgivingArrayElementTarget")]
    [InlineData("NullForgivingPointerIndirectionTarget")]
    [InlineData("NullForgivingPointerMemberTarget")]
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
    [InlineData("NullForgivingRefCallTarget")]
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
    [InlineData("AssignmentOfATupleLiteral")]
    [InlineData("AssignmentOfAUserDefinedAnd")]
    public void BindsBeforeValue_AssignmentTheBinderHandles_IsTrue(string method)
    {
        var (assignment, model) = GetAssignment(method);

        Assert.True(DeconstructionTargets.BindsBeforeValue(assignment, model));
    }

    // The split pass of the IR orders the two plain assignments. A split in the value of ??= runs even where the target
    // is not null (#3130)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("AssignmentOfABoolAnd")]
    [InlineData("CompoundAssignment")]
    [InlineData("CoalesceOfAField")]
    public void BindsBeforeValue_AssignmentThatTheBinderLeaves_IsFalse(string method)
    {
        var (assignment, model) = GetAssignment(method);

        Assert.False(DeconstructionTargets.BindsBeforeValue(assignment, model));
    }

    // The binder orders the last three as well, but CURI0062 stays for them in a stack kernel that reads the mask
    // mutant: asking BindsBeforeValue instead accepts the last three
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ArrayElementTarget", true)]
    [InlineData("SpanElementTarget", true)]
    [InlineData("RefCallTarget", true)]
    [InlineData("NestedTuple", true)]
    [InlineData("SetterOfRefCallTarget", false)]
    [InlineData("AssignmentOfATupleLiteral", false)]
    [InlineData("AssignmentOfAUserDefinedAnd", false)]
    public void IsAcceptedOnMaskedStacks_Assignment_IsTrueForADeconstructionWithoutASetter(string method, bool expected)
    {
        var (assignment, model) = GetAssignment(method);

        Assert.Equal(expected, DeconstructionTargets.IsAcceptedOnMaskedStacks(assignment, model));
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

    // ValueParts is bound by LocationPartSpiller, so every target classified so must be one whose parts it walks, and
    // a target it does not walk must not be bound as InPlace either: one row per form of the case file
    // mutant: dropping the x! arm of LocationPartSpiller.HasParts makes the null-forgiving elements Unknown
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Classify_EveryFormOfTheCaseFile_AgreesWithTheFormsTheSpillerWalks()
    {
        var methods = s_compilation.SyntaxTrees
            .SelectMany(static t => t.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(static m => m.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(static a => a.Left is TupleExpressionSyntax))
            .Select(static m => m.Identifier.ValueText)
            .ToArray();

        var disagreements = methods
            .Select(static method =>
            {
                var (targets, model) = GetTargets(method);
                var leaf = DeconstructionTargets.Leaves(targets)[0];
                var kind = DeconstructionTargets.Classify(leaf, model);
                var parts = LocationPartSpiller.HasParts(leaf);
                var agrees = kind switch
                {
                    DeconstructionTargetKind.ValueParts => parts == true,
                    DeconstructionTargetKind.InPlace => parts != true,
                    _ => true
                };
                return (method, kind, parts, agrees);
            })
            .Where(static entry => !entry.agrees)
            .Select(static entry => $"{entry.method}: {entry.kind}, parts {entry.parts}")
            .ToArray();

        Assert.True(methods.Length > 30, $"Only {methods.Length} forms were read from the case file.");
        Assert.Empty(disagreements);
    }

    // The index of a null-forgiving target writes i, so it cannot stay in place: the spiller evaluates it into a
    // temporary, as it does without the operator
    // mutant: dropping the x! arm of LocationPartSpiller.SpillLocation leaves i++ in the target
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("NullForgivingArrayElementTarget")]
    [InlineData("ParenthesizedNullForgivingArrayElementTarget")]
    [InlineData("NullForgivingParenthesizedArrayElementTarget")]
    [InlineData("NullForgivingFieldOfArrayElementTarget")]
    [InlineData("FieldOfNullForgivingArrayElementTarget")]
    [InlineData("NullForgivingPointerIndirectionTarget")]
    [InlineData("NullForgivingPointerMemberTarget")]
    public void SpillLocation_NullForgivingTargetWithAWritingPart_SpillsThePart(string method)
    {
        var (assignment, model) = GetAssignment(method);
        var leaves = DeconstructionTargets.Leaves((TupleExpressionSyntax)assignment.Left);
        var arguments = DeconstructionTargets.AsArguments(leaves, assignment.Right);
        var spilled = 0;

        var location = LocationPartSpiller.SpillLocation(leaves[0], arguments, 0, model, part =>
        {
            spilled++;
            return SyntaxFactory.IdentifierName("spilled" + spilled);
        });

        Assert.Equal(
            (true, false),
            (spilled > 0, location.ToString().Contains("++", System.StringComparison.Ordinal))
        );
    }

    // The liveness of the cross-barrier rules asks the twin of the spiller: what the spiller evaluates before the call is
    // not read again after it
    // mutant: dropping the x! arm of SpilledArguments.IsInSpilledLocationPart calls the part read after the split
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("NullForgivingArrayElementTarget")]
    [InlineData("ParenthesizedNullForgivingArrayElementTarget")]
    [InlineData("NullForgivingFieldOfArrayElementTarget")]
    [InlineData("FieldOfNullForgivingArrayElementTarget")]
    [InlineData("NullForgivingPointerIndirectionTarget")]
    [InlineData("NullForgivingPointerMemberTarget")]
    public void IsInSpilledLocationPart_NullForgivingLocationWithAWritingPart_IsTrue(string method)
    {
        var (assignment, model) = GetAssignment(method);
        var leaves = DeconstructionTargets.Leaves((TupleExpressionSyntax)assignment.Left);
        var arguments = DeconstructionTargets.AsArguments(leaves, assignment.Right);
        var use = leaves[0].DescendantNodes()
            .OfType<PostfixUnaryExpressionSyntax>()
            .First(static postfix => postfix.IsKind(SyntaxKind.PostIncrementExpression));

        Assert.True(SpilledArguments.IsInSpilledLocationPart(leaves[0], use, arguments, 0, model));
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
