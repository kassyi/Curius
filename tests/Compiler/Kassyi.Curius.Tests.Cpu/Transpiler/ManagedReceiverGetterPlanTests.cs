#nullable enable
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Semantics;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// Whether the managed path runs a getter on the element itself (<c>Update</c>) or on the value it read
/// (<see cref="ManagedRaceAccess"/>), for each form in which the getter can use its struct
/// (<c>ManagedReceiverGetterCases.cs</c>). A change taken as a read is lost without a diagnostic; a read taken as a change
/// is recorded as a write of the element.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedReceiverGetterPlanTests
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Transpiler/ManagedReceiverGetterCases.cs");
    private static readonly Compilation s_compilation = CreateUnsafe(s_source);

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("RefConditionalStep")]
    [InlineData("RefConditionalNested")]
    [InlineData("RefConditionalLocal")]
    [InlineData("RefConditionalField")]
    [InlineData("RefConditionalCall")]
    [InlineData("RefConditionalGetter")]
    [InlineData("RefConditionalDeconstruction")]
    [InlineData("RefConditionalArgument")]
    [InlineData("RefConditionalOfArrays")]
    [InlineData("RefConditionalOfReferences")]
    [InlineData("RefAssignmentValue")]
    [InlineData("InlineArrayElement")]
    [InlineData("InlineArrayFromEnd")]
    [InlineData("InlineArrayElementRef")]
    [InlineData("InlineArraySpanLocal")]
    [InlineData("InlineArraySpanArgument")]
    [InlineData("InlineArraySpanElement")]
    [InlineData("InlineArraySpanFromEnd")]
    [InlineData("InlineArraySpanSlice")]
    [InlineData("InlineArrayRangeElement")]
    [InlineData("InlineArrayRangeOfRange")]
    [InlineData("InlineArrayRangeFill")]
    [InlineData("InlineArrayForEachRef")]
    [InlineData("InlineArraySpanForEachRef")]
    [InlineData("FixedBufferElement")]
    [InlineData("FixedBufferElementRef")]
    [InlineData("FixedBufferStatement")]
    [InlineData("AddressOfField")]
    [InlineData("RefProperty")]
    [InlineData("SpanProperty")]
    [InlineData("OldExtension")]
    [InlineData("NewExtension")]
    [InlineData("NewExtensionGetter")]
    [InlineData("CompoundOperator")]
    [InlineData("ImplicitIndexer")]
    [InlineData("BackingField")]
    [InlineData("PartialProperty")]
    [InlineData("CoalesceAssignment")]
    [InlineData("AsRefOfIn")]
    [InlineData("SpanOfField")]
    [InlineData("ForEachOfStruct")]
    [InlineData("DeconstructCall")]
    [InlineData("PatternWithGetter")]
    [InlineData("CallsMethod")]
    [InlineData("ReadsGetter")]
    public void Plan_GetterThatChangesItsStruct_IsAnUpdate(string getter) =>
        Assert.Equal("Update", DescribeRead(s_compilation, getter));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("RefConditionalRead")]
    [InlineData("ConditionalRead")]
    [InlineData("RefReadonlyLocal")]
    [InlineData("RefReadonlyConditionalLocal")]
    [InlineData("RefPropertyRead")]
    [InlineData("ReadonlyRefPropertyRead")]
    [InlineData("InlineArrayRead")]
    [InlineData("InlineArrayCopy")]
    [InlineData("InlineArrayForEach")]
    [InlineData("InlineArrayReadOnlySpan")]
    [InlineData("InlineArraySpanElementRead")]
    [InlineData("InlineArraySpanLength")]
    [InlineData("FixedBufferRead")]
    [InlineData("PointerElementWrite")]
    [InlineData("PointerIndirectionWrite")]
    [InlineData("StackAllocSize")]
    [InlineData("ArrayElementWrite")]
    [InlineData("BackingFieldRead")]
    [InlineData("PartialPropertyRead")]
    [InlineData("CopyThenCall")]
    [InlineData("CastThenCall")]
    [InlineData("CopyOfThis")]
    [InlineData("WithCopy")]
    [InlineData("ReadonlyField")]
    [InlineData("ReadonlyGetter")]
    [InlineData("ExtensionByValue")]
    [InlineData("PatternWithField")]
    [InlineData("SwitchOnField")]
    [InlineData("LoopCondition")]
    [InlineData("NameOfField")]
    [InlineData("Interpolated")]
    [InlineData("TupleValue")]
    public void Plan_GetterThatOnlyReadsItsStruct_IsARead(string getter) =>
        Assert.Equal("Read", DescribeRead(s_compilation, getter));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ConstrainedGetter", "Update")]
    [InlineData("ThroughRefField", "Update")]
    [InlineData("ThroughRefReadonlyField", "Read")]
    [InlineData("ThroughFixedRefField", "Update")]
    [InlineData("ThroughRefFieldOfIn", "Update")]
    public void Plan_ChangingGetterOnAReceiver_IsAnUpdateWhereTheReceiverIsWritable(string method, string expected)
    {
        var tree = s_compilation.SyntaxTrees.Single();
        var body = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == method)
            .ExpressionBody;
        var access = Assert.IsType<MemberAccessExpressionSyntax>(body?.Expression);

        Assert.Equal(expected, DescribeReceiver(s_compilation, access));
    }

    // The body of a getter of a referenced library is not visible: one that is not readonly may change its struct
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReceiverGetters", "InlineArrayElement", true, "Update")]
    [InlineData("ReceiverGetters", "InlineArrayElement", false, "Update")]
    [InlineData("ReceiverGetters", "RefReadonlyLocal", true, "Update")]
    [InlineData("Counter", "Twice", true, "Read")]
    [InlineData("Counter", "Twice", false, "Read")]
    public void Plan_GetterOfAReferencedLibrary_IsAnUpdateUnlessItIsReadonly(string type, string getter, bool compiled,
        string expected)
    {
        var source = "class Use { void M(ManagedReceiverGetterCases." + type + "[] a) { _ = a[0]." + getter + "; } }";
        var caller = CreateUnsafe(source).AddReferences(ReferToCases(compiled));

        Assert.Equal(expected, DescribeRead(caller, getter));
    }

    // A method runs on the element where it can change it, and on the value that was read where it cannot. Both are
    // reported as a read: whether the method writes is not known here, and a write that is not made would be a false
    // race mutant: ManagedRaceAccess.cs:GetReceiverUse RaceUse.None for a library method that may change its struct
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("a[0].Bump()", "ReadWritable")]
    [InlineData("a[0].GetHashCode()", "Read")]
    [InlineData("a[0].N.ToString()", "Read")]
    public void Plan_MethodOfAReferencedLibrary_RunsOnTheElementWhereItMayChangeIt(string call, string expected)
    {
        var caller = CreateUnsafe("class Use { void M(ManagedReceiverGetterCases.Counter[] a) => " + call + "; }")
            .AddReferences(ReferToCases(compiled: true));
        var access = caller.SyntaxTrees
            .Single()
            .GetRoot()
            .DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Select(static i => i.Expression)
            .OfType<MemberAccessExpressionSyntax>()
            .Single();

        Assert.Equal(expected, ManagedRaceAccess.GetUse(access.Expression, caller.GetSemanticModel(access.SyntaxTree)).ToString());
    }

    // C# runs the method on a copy of a receiver that is readonly, however the receiver is written; a reference to write
    // to it does not compile
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("in Pair p", "p[0]", "Read")]
    [InlineData("in Pair p", "p[^1]", "Read")]
    [InlineData("in Pair p", "p[0..1][0]", "Read")]
    [InlineData("in Pair p", "p[0]!", "Read")]
    [InlineData("in Pair p", "(p[0])!", "Read")]
    [InlineData("in Pair p", "p![0]", "Read")]
    [InlineData("in ManagedReceiverGetterCases.Counter p", "p!", "Read")]
    [InlineData("System.ReadOnlySpan<Pair> p", "p[0][0]", "Read")]
    [InlineData("ref Pair p", "p[0]", "ReadWritable")]
    [InlineData("ref Pair p", "p[0]!", "ReadWritable")]
    [InlineData("System.Span<Pair> p", "p[0][0]!", "ReadWritable")]
    public void Plan_MethodOfAReferencedLibraryOnAReceiver_RunsOnACopyWhereTheReceiverIsReadonly(string parameter,
        string receiver, string expected)
    {
        var caller = CreateUnsafe($$"""
                [System.Runtime.CompilerServices.InlineArray(2)]
                struct Pair { ManagedReceiverGetterCases.Counter _first; }
                class Use { void M({{parameter}}) => {{receiver}}.Bump(); }
                """)
            .AddReferences(ReferToCases(compiled: true));
        Assert.Empty(caller.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var access = caller.SyntaxTrees
            .Single()
            .GetRoot()
            .DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Single(static m => m.Name.Identifier.ValueText == "Bump");

        // A location followed by ! is reported once: by itself where the call may write it, by its operand where the
        // call only reads it
        var model = caller.GetSemanticModel(access.SyntaxTree);
        var reported = new[] { access.Expression, access.Expression.UnwrapParenthesesAndNullForgiving() }
            .Distinct()
            .Select(location => ManagedRaceAccess.PlanLocation(location, model)?.Use.ToString())
            .OfType<string>();
        Assert.Equal(new[] { expected }, reported);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Cases_TheSource_HasNoErrors() =>
        Assert.Empty(s_compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

    private static Compilation CreateUnsafe(string source)
    {
        var compilation = RoslynTestUtility.CreateCompilation(source);
        return compilation.WithOptions(compilation.Options.WithAllowUnsafe(true));
    }

    // The cases as a compiled library, or as a project reference of the IDE, whose symbols have syntax that the caller
    // cannot bind
    private static MetadataReference ReferToCases(bool compiled)
    {
        if (!compiled)
        {
            return s_compilation.ToMetadataReference();
        }

        using var image = new MemoryStream();
        Assert.True(s_compilation.Emit(image).Success);
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    // The use of the element that the statement _ = a[i].<getter> reads the getter of
    private static string DescribeRead(Compilation compilation, string getter)
    {
        var access = compilation.SyntaxTrees
            .Single()
            .GetRoot()
            .DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Single(m => m.Name.Identifier.ValueText == getter &&
                         m is { Expression: ElementAccessExpressionSyntax, Parent: AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "_" } } });
        return DescribeReceiver(compilation, access);
    }

    private static string DescribeReceiver(Compilation compilation, MemberAccessExpressionSyntax access) =>
        ManagedRaceAccess.PlanLocation(access.Expression, compilation.GetSemanticModel(access.SyntaxTree))?.Use.ToString() ??
        "None";
}
