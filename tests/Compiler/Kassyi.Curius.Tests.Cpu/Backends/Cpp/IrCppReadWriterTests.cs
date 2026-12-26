#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Sequencing;
using Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ writer of what is read through a receiver on its own (<see cref="IrCppMemberWriter"/>,
/// <see cref="IrCppElementWriter"/>): the three forms of the receiver of a method, the environment that gives them,
/// and the errors raised instead of a stand-in text.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCppReadWriterTests
{
    public const string ReadCases = "Ir/IrCppReadCases.cs";
    public const string ReadType = "IrCppCases.IrCppReadCases";
    public const string CounterType = "IrCppCases.IrReadCounter";

    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());

    // Roslyn has no operation for the indirection of a pointer, so p->x is a field over an opaque receiver: the row of
    // the field never meets a pointer receiver it would write with a dot
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Build_PointerMemberAccess_HasAnOpaqueReceiver()
    {
        var body = SequencedBody(ReadType, "PointerMemberField");

        var field = IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body).OfType<IrFieldReference>().Single();
        Assert.IsType<IrOpaqueExpression>(field.Receiver);
        var result = IrBodyLoweringTests.Lower(ReadCases, ReadType, "PointerMemberField");
        Assert.Null(result.Body);
        Assert.DoesNotContain(result.Unsupported, static key => key.ToString().EndsWith("IrFieldReference/Field",
            StringComparison.Ordinal));
    }

    // The form of the method, the text of its receiver, whether a member read without this. is qualified, and what
    // comes before the member name for x and for this.x
    public static TheoryData<string, string, bool, string, string> ReceiverForms => new()
    {
        // An instance device function: the receiver is the explicit pointer parameter
        { "ReceiverParameter", ReceiverParameterText, true, ReceiverParameterText + ".", ReceiverParameterText + "." },
        // A lowered constructor: the receiver is a local struct value
        { "ConstructorSelf", CuriusInternalNames.Lowering.ConstructorSelf, true,
            CuriusInternalNames.Lowering.ConstructorSelf + ".", CuriusInternalNames.Lowering.ConstructorSelf + "." },
        // A member function: C++ finds a member read without this. by itself
        { "MemberFunction", "(*this)", false, "", "(*this)." }
    };

    private static string ReceiverParameterText => "(*" + CuriusInternalNames.Lowering.ReceiverParameter + ")";

    [Theory]
    [MemberData(nameof(ReceiverForms))]
    [Scenario(TestScenario.HappyPath)]
    public void WriteField_ThreeReceiverForms_FollowThePlan(string form, string thisText, bool qualifies,
        string implicitPrefix, string explicitPrefix)
    {
        var member = MemberText(CounterType, "Total");

        Assert.Equal((form, implicitPrefix + member), (form, WriteFirstField("ImplicitField", thisText, qualifies)));
        Assert.Equal((form, explicitPrefix + member), (form, WriteFirstField("ExplicitField", thisText, qualifies)));
    }

    // The adapter over a running transpilation writes the receiver the syntax route writes for this, and the plan of
    // the body writes the receiver of a member read without this. exactly where the syntax route does
    [Theory]
    [InlineData("ReceiverParameter", true, true)]
    [InlineData("ConstructorSelf", true, true)]
    [InlineData("MemberFunction", true, false)]
    [InlineData("ReceiverParameter", false, false)]
    [InlineData("ConstructorSelf", false, false)]
    [Scenario(TestScenario.HappyPath)]
    public void TranspilationEnvironment_EachSelfForm_WritesWhatTheSyntaxRouteWrites(string formName, bool withType,
        bool qualifies)
    {
        var form = formName switch
        {
            "ReceiverParameter" => SelfForm.ReceiverParameter,
            "ConstructorSelf" => SelfForm.ConstructorSelf,
            _ => SelfForm.MemberFunction
        };
        var compilation = IrTestCases.Compile(ReadCases);
        var type = compilation.GetTypeByMetadataName(CounterType) ?? throw new InvalidOperationException(CounterType);
        var tree = type.DeclaringSyntaxReferences[0].SyntaxTree;
        using var visitor = RoslynToCudaVisitor.Rent(s_plain.Dialect, compilation.GetSemanticModel(tree));
        visitor.Context.Emitter.StructSelf = new StructSelfReference(withType ? type : null, form);
        var environment = new TranspilationCppEnvironment(visitor, s_plain);

        using var syntaxWriter = new SourceWriter();
        visitor.Context.Emitter.Writer = syntaxWriter;
        ThisExpressionTranspilerRule.AppendSelf(ref visitor.Context);
        using var irWriter = new SourceWriter();
        visitor.Context.Emitter.Writer = irWriter;
        environment.AppendThis();

        var expected = form switch
        {
            SelfForm.ReceiverParameter => ReceiverParameterText,
            SelfForm.ConstructorSelf => CuriusInternalNames.Lowering.ConstructorSelf,
            _ => "(*this)"
        };
        Assert.Equal(expected, syntaxWriter.ToString());
        Assert.Equal(expected, irWriter.ToString());
        Assert.Equal(qualifies ? IrCppImplicitThis.Written : IrCppImplicitThis.Omitted,
            IrCppMethodBodies.ImplicitThisOf(visitor.Context.Emitter.StructSelf));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Writer_SyntheticThisOutsideAField_Throws()
    {
        var body = SequencedBody(CounterType, "ImplicitField");
        var field = IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body).OfType<IrFieldReference>().Single();
        var self = Assert.IsType<IrVariableReference>(field.Receiver);
        Assert.True(self.Source.Synthesized);
        using var environment = new RecordingCppEnvironment(s_plain);
        var context = ContextOf(environment, body, IrCppImplicitThis.Written);

        Assert.Throws<InvalidOperationException>(() => IrCppLeafWriter.WriteVariable(self, in context));
        Assert.Equal("", environment.Text);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Names_MemberNameOfUnplannedNode_Throws()
    {
        var planned = SequencedBody(CounterType, "ImplicitField");
        var other = SequencedBody(CounterType, "ExplicitField");
        var names = IrCppNames.Create(planned, new TranspilerCppNameSource());
        var plannedField = IrNodeChildren.DescendantsAndSelf(planned.Sequenced.Body)
            .OfType<IrFieldReference>()
            .Single();
        var otherField = IrNodeChildren.DescendantsAndSelf(other.Sequenced.Body).OfType<IrFieldReference>().Single();

        Assert.Equal(MemberText(CounterType, "Total"), names.MemberName(plannedField));
        Assert.Throws<InvalidOperationException>(() => names.MemberName(otherField));
    }

    // Each form left to the syntax route is reached by its case and keeps the method off the IR route under its key
    [Theory]
    [InlineData(ReadType, "StackArrayElement", "IrElementReference/StackArray")]
    [InlineData(ReadType, "ElementOfIndexOrRange", "IrElementReference/IndexOrRange")]
    [InlineData(ReadType, "StringElement", "IrElementReference/Type:String")]
    [InlineData(ReadType, "StaticField", "IrFieldReference/Static")]
    [InlineData(ReadType, "TupleField", "IrFieldReference/TupleElement")]
    [InlineData(ReadType, "PackedField", "IrFieldReference/PackedLayout")]
    [InlineData(ReadType, "LongLength", "IrPropertyReference/ArrayMember")]
    [InlineData(CounterType, "Twice", "IrVariableReference/ImplicitThisNotField")]
    [Scenario(TestScenario.SadPath)]
    public void Support_ReadCaseLeftToTheSyntaxRoute_IsUnspelledUnderItsKey(string type, string name, string key)
    {
        var result = IrBodyLoweringTests.Lower(ReadCases, type, name, s_plain.Dialect);

        Assert.Null(result.Body);
        Assert.Contains("NativePlain:" + key, result.Unsupported.Select(static unsupported => unsupported.ToString()));
    }

    // The member name the syntax route writes after the dot for a field of an emitted struct
    private static string MemberText(string type, string field)
    {
        var compilation = IrTestCases.Compile(ReadCases);
        var symbol = (compilation.GetTypeByMetadataName(type) ?? throw new InvalidOperationException(type))
            .GetMembers(field)
            .OfType<IFieldSymbol>()
            .Single();
        return CppNameResolver.Resolve(symbol, symbol.Name, s_plain.Dialect).ToString();
    }

    private static string WriteFirstField(string method, string thisText, bool qualifies)
    {
        var body = SequencedBody(CounterType, method);
        var field = IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body).OfType<IrFieldReference>().Single();
        using var environment = new RecordingCppEnvironment(s_plain) { ThisText = thisText };
        var context = ContextOf(environment, body,
            qualifies ? IrCppImplicitThis.Written : IrCppImplicitThis.Omitted);
        IrCppExpressionWriter.Write(field, in context);
        return environment.Text;
    }

    private static IrCppContext ContextOf(RecordingCppEnvironment environment, IrBody body,
        IrCppImplicitThis implicitThis)
    {
        var outputs = new IrEmissionOutputs(IrTestCases.Compile(ReadCases), "Method", null, [],
            ImmutableArray.CreateBuilder<INamedTypeSymbol>(), ImmutableArray.CreateBuilder<IMethodSymbol>());
        return new IrCppContext(environment, IrCppNames.Create(body, new TranspilerCppNameSource()), outputs, body,
            IrCppReturnForm.DeviceFunction, IrCppParameterPointers.ByRefKind, implicitThis);
    }

    // The body of a method with its decisions and sequences, as TryLower builds it before the support check
    internal static IrBody SequencedBody(string type, string name)
    {
        var compilation = IrTestCases.Compile(ReadCases);
        var method = IrTestCases.FindMethod(compilation, type, name);
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var classified = front.Classified ?? throw new InvalidOperationException("Expected classified IR.");
        var context = IrDecisionTestContext.Create(compilation, classified, s_plain.Dialect);
        var decided = IrDecisions.Decide(classified, context);
        var sequenced = IrSequencer.Sequence(decided, new IrSequenceContext(context));
        return new IrBody(front, s_plain, decided, sequenced, context);
    }
}
