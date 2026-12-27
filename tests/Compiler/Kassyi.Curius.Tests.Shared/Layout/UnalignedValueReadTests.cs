#nullable enable
using System.Linq;
using Kassyi.Curius.Compiler.Semantics;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using static Kassyi.Curius.Tests.Shared.Layout.TypeLayoutTestHelper;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// <see cref="UnalignedValueRead"/>: which reads of a field at an odd offset of a packed struct are made on a copy of
/// the value, and which are left on the field itself (a write, a reference, a receiver that needs the struct where it
/// lies).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class UnalignedValueReadTests
{
    private const string CaseFile = "Layout/UnalignedValueReadCases.cs";

    // The statement that follows the comment "// <name>", exactly one in the file: a missing row, a doubled one or one
    // whose name only contains another fails instead of passing
    private static (SemanticModel Model, StatementSyntax Statement) FindStatement(string name)
    {
        var (_, tree, model) = RoslynTestUtility.GetTestCaseContext(CaseFile);
        var statement = tree.GetRoot().DescendantNodes()
            .OfType<StatementSyntax>()
            .Single(statement => statement.GetLeadingTrivia().ToString().AsSpan().Trim().SequenceEqual("// " + name));
        return (model, statement);
    }

    // The <occurrence>th expression of the statement that names the field <field>: a member access that ends in it, or
    // the bare name of a field of this
    private static (SemanticModel Model, ExpressionSyntax Node) Find(string name, string field, int occurrence = 0)
    {
        var (model, statement) = FindStatement(name);
        var node = statement.DescendantNodes()
            .OfType<ExpressionSyntax>()
            .Where(candidate => candidate switch
            {
                MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == field,
                IdentifierNameSyntax identifier => identifier.Identifier.ValueText == field &&
                                                   identifier.Parent is not MemberAccessExpressionSyntax parent ||
                                                   identifier.Parent is MemberAccessExpressionSyntax
                                                       { Name: var accessName } &&
                                                   accessName != identifier &&
                                                   identifier.Identifier.ValueText == field,
                _ => false
            })
            .ElementAt(occurrence);
        return (model, node);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Cases_TestCaseCompilation_HasNoErrors()
    {
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext(CaseFile);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ElementRead", "A", 0)]
    [InlineData("LengthRead", "A", 0)]
    [InlineData("ForEachSource", "A", 0)]
    [InlineData("ValueArgument", "A", 0)]
    [InlineData("ImplicitSpanConversion", "A", 0)]
    [InlineData("BareField", "A", 0)]
    [InlineData("NestedPath", "A", 0)]
    [InlineData("ReadOnlyMemberReceiver", "S", 0)]
    [InlineData("ReadOnlyIndexerSetter", "S", 0)]
    [InlineData("ValueExtensionBlockReceiver", "S", 0)]
    [InlineData("UserStructValueRead", "V", 0)]
    [InlineData("UserStructArgument", "V", 0)]
    [InlineData("NullableMethodReceiver", "O", 0)]
    [InlineData("NullableCoalesce", "O", 0)]
    [InlineData("AssignmentValue", "A", 1)]
    [InlineData("NullableStructValue", "O", 0)]
    [InlineData("NullableValueField", "O", 0)]
    [InlineData("NullableBagData", "Bag", 0)]
    public void TryPlan_ValueRead_IsPlanned(string name, string field, int occurrence)
    {
        // mutant: IsReadAsValue is always false
        var (model, node) = Find(name, field, occurrence);

        Assert.True(UnalignedValueRead.TryPlan(node, model, s_cudaDialect, out _), name);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void TryPlan_NestedPath_NamesTheOutermostStructAndTheFieldsAfterIt()
    {
        // mutant: the path is cut to its last member
        var (model, node) = Find("NestedPath", "A");

        Assert.True(UnalignedValueRead.TryPlan(node, model, s_cudaDialect, out var path));
        Assert.Equal(["In", "A"], path.Members.Select(static member => member.Name));
        Assert.IsType<ElementAccessExpressionSyntax>(path.Base);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("NullableStructValue", "O", "Value")]
    [InlineData("NullableBagData", "Bag", "Data")]
    public void TryPlan_MemberOfNullableValue_CopiesTheNullableOnly(string name, string nullable, string member)
    {
        // The checked read of Value returns a copy, so the whole Nullable is copied before it and nothing after it
        // mutant: Nullable.Value is a member of the path
        var (model, node) = Find(name, nullable);
        var (_, selected) = Find(name, member);

        Assert.True(UnalignedValueRead.TryPlan(node, model, s_cudaDialect, out var path), name);
        Assert.Equal([nullable], path.Members.Select(static m => m.Name));
        Assert.False(UnalignedValueRead.TryPlan(selected, model, s_cudaDialect, out _), name);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("AssignmentTarget", "A", 0)]
    [InlineData("CompoundAssignmentTarget", "V", 0)]
    [InlineData("IncrementTarget", "V", 0)]
    [InlineData("DeconstructionTarget", "A", 0)]
    [InlineData("CoalesceAssignmentTarget", "A", 0)]
    [InlineData("RefArgument", "A", 0)]
    [InlineData("ParenthesizedRefArgument", "A", 0)]
    [InlineData("OutArgument", "A", 0)]
    [InlineData("ImplicitInArgument", "A", 0)]
    [InlineData("RefThisExtensionReceiver", "S", 0)]
    [InlineData("InThisExtensionReceiver", "S", 0)]
    [InlineData("RefExtensionBlockReceiver", "S", 0)]
    [InlineData("RefExtensionBlockSetter", "S", 0)]
    [InlineData("RefLocalInitializer", "A", 0)]
    [InlineData("ParenthesizedRefLocalInitializer", "A", 0)]
    [InlineData("RefReturn", "A", 0)]
    [InlineData("RefReassignment", "A", 0)]
    [InlineData("RefConditional", "A", 0)]
    public void TryPlan_WriteOrReference_IsNotPlanned(string name, string field, int occurrence)
    {
        // mutant: the assignment target, the deconstruction, ??=, the argument ref kind or the ref syntax check is
        // removed
        var (model, node) = Find(name, field, occurrence);

        // A row that is not unaligned would pass without reaching the check it names
        Assert.True(UnalignedMemberPath.TryFind(node, model, s_cudaDialect, out _), name);
        Assert.False(UnalignedValueRead.TryPlan(node, model, s_cudaDialect, out _), name);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("AlignedField", "A")]
    [InlineData("DefaultLayoutField", "A")]
    [InlineData("ScalarField", "I")]
    [InlineData("FieldOfAUserStructField", "X")]
    public void TryPlan_NothingToCopy_IsNotPlanned(string name, string field)
    {
        var (model, node) = Find(name, field);

        Assert.False(UnalignedValueRead.TryPlan(node, model, s_cudaDialect, out _), name);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("FieldOfAUserStructField", "V")]
    [InlineData("FieldOfAUserStructFieldNested", "In")]
    [InlineData("UserStructDeviceFunctionReceiver", "V")]
    [InlineData("UserStructReadOnlyDeviceFunctionReceiver", "V")]
    [InlineData("UserStructAccessorReceiver", "V")]
    [InlineData("UserStructAutoPropertyReceiver", "V")]
    [InlineData("InlineArrayElement", "Arr")]
    [InlineData("NullableHasValue", "O")]
    [InlineData("NullableConditionalAccess", "O")]
    [InlineData("InlineArrayForEach", "Arr")]
    public void TryPlan_StructSelectedOrCalled_IsNotPlanned(string name, string field)
    {
        // mutant: a struct is copied wherever it is read
        var (model, node) = Find(name, field);

        Assert.True(UnalignedMemberPath.TryFind(node, model, s_cudaDialect, out _), name);
        Assert.False(UnalignedValueRead.TryPlan(node, model, s_cudaDialect, out _), name);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("NonReadOnlyMemberReceiver")]
    [InlineData("SetterReceiver")]
    [InlineData("ReceiverOfAnAssignedField")]
    public void IsReadAsValue_ReceiverThatMayWrite_IsFalse(string name)
    {
        // mutant: IsValueReceiver ignores IsReadOnly; the outer field selection is not followed upwards
        var (model, node) = Find(name, "In");

        Assert.False(UnalignedValueRead.IsReadAsValue(node, model), name);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsReadAsValue_ValueRead_IsTrue()
    {
        var (model, node) = Find("ElementRead", "A");

        Assert.True(UnalignedValueRead.IsReadAsValue(node, model));
    }
}
