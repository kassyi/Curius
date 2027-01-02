#nullable enable
using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Classifying;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies the effects of IR expressions (#1561): which operands interfere, from the classification of the calls,
/// and the cases where the IR follows the meaning that the syntax walk of <see cref="ExpressionEffects"/> does not see.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrEffectsTests
{
    private static Compilation Compilation => IrTestCases.Compile("Ir/IrClassifierCases.cs");

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_LocalBeforeACallThatWritesItByRef_Interferes()
    {
        var (left, right) = Operands("LocalPlusSetRef");

        Assert.Equal("{x}", left.Reads.ToString());
        Assert.Equal("{x}", right.Writes.ToString());
        Assert.True(left.InterferesWith(right));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_ElementBeforeACallThatWritesMemory_Interferes()
    {
        var (left, right) = Operands("ElementPlusWriteArray");

        Assert.Equal("{memory, data}", left.Reads.ToString());
        Assert.True(right.Writes.Memory);
        Assert.True(left.InterferesWith(right));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_ScalarMath_ReadsOnlyItsOperands()
    {
        var effects = EffectsOfResult("ScalarMath");

        Assert.Equal("{a, b}", effects.Reads.ToString());
        Assert.True(effects.Writes.IsEmpty);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_ArrayAsSpan_ReadsNoMemory()
    {
        var effects = EffectsOfResult("AsSpanView");

        Assert.Equal("{data}", effects.Reads.ToString());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_PureDeviceFunction_ReadsMemoryAndWritesNothing()
    {
        var effects = EffectsOfResult("CallsPure");

        Assert.Equal("{memory, x}", effects.Reads.ToString());
        Assert.True(effects.Writes.IsEmpty);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_OutDiscard_WritesNothing()
    {
        // The syntax walk takes the discard as a location in memory
        var effects = EffectsOfResult("DiscardOut");

        Assert.True(effects.Writes.IsEmpty);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_GetterThroughImplicitThis_WritesTheReceiver()
    {
        // Count + NextInt: the getter of NextInt changes Count through the implicit this, so the read of Count must
        // come first
        var method = IrTestCases.Build("Ir/IrClassifierCases.cs", "IrClassifierCases.Counter", "get_ReadThenNext");
        var classified = IrClassifier.Classify(method, Compilation);
        var returned = Assert.IsType<IrReturn>(Assert.Single(classified.Body.Statements));
        var binary = Assert.IsType<IrBinary>(returned.Value);

        var left = IrEffects.Of(binary.Left, Compilation);
        var right = IrEffects.Of(binary.Right, Compilation);

        Assert.IsType<IrPropertyReference>(binary.Right);
        Assert.True(right.Writes.Memory);
        Assert.True(left.InterferesWith(right));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void OfLocation_ArrayElement_ReadsTheArrayAndIndexOnly()
    {
        var binary = (IrBinary)IrTestCases.Result(IrClassifierTests.Classify("ElementPlusWriteArray"));

        var location = IrEffects.OfLocation(binary.Left, Compilation);
        var read = IrEffects.OfLocation(binary.Left, Compilation, readsValue: true);

        Assert.Equal("{data}", location.Reads.ToString());
        Assert.Equal("{data, memory}", Normalize(read.Reads.ToString()));
    }

    // A user-defined operator is a call, in an expression and in a compound assignment alike: it reads its operands
    // and memory, and writes memory (and the target of a compound assignment)
    [Theory]
    [InlineData("MemberOfBinaryOperatorResult", "{a, memory, n}", "{memory}")]
    [InlineData("CompoundUserOperator", "{a, memory, n}", "{a, memory}")]
    [Scenario(TestScenario.Boundary)]
    public void Of_UserDefinedOperator_ReadsAndWritesMemory(string methodName, string reads, string writes)
    {
        const string Cases = "Ir/IrInvariantFormCases.cs";
        var compilation = IrTestCases.Compile(Cases);
        var method = IrTestCases.Build(Cases, "IrInvariantFormCases.IrInvariantForms", methodName);
        var call = IrNodeChildren.DescendantsAndSelf(method.Body)
            .OfType<IrExpression>()
            .Single(static node => node is IrBinary { Operator.Method: not null }
                or IrCompoundAssignment { Operator.Method: not null });

        var effects = IrEffects.Of(call, compilation);

        Assert.Equal(reads, Normalize(effects.Reads.ToString()));
        Assert.Equal(writes, Normalize(effects.Writes.ToString()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_CastOfATuple_RunsTheUserConversionOfItsElement()
    {
        // ((int, int))t of a (Cv, int) converts Cv by its operator, which no node of the tree names
        const string Cases = "Analysis/ArgumentOrderCallCases.cs";
        var method = IrTestCases.Build(Cases, "ArgumentOrderCases.Cases", "C_TupleCastIn");
        var cast = IrNodeChildren.DescendantsAndSelf(method.Body)
            .OfType<IrConversion>()
            .Single(static node => node is { IsImplicit: false, Type: INamedTypeSymbol { IsTupleType: true } });

        var effects = IrEffects.Of(cast, IrTestCases.Compile(Cases));

        Assert.True(effects.Writes.Memory);
        Assert.True(effects.MayThrow);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_OperandMovedIntoATemporary_LeavesItsCallOut()
    {
        // data[0] + Write(data) after a pass evaluated Write(data) into a temporary, which keeps the span of the call
        var binary = (IrBinary)IrTestCases.Result(IrClassifierTests.Classify("ElementPlusWriteArray"));
        var source = binary.Right.Source.AsSynthesized();
        var temporary = IrVariable.CreateTemporary(binary.Right.Type, RefKind.None, "test", source);
        var moved = binary.Update(binary.Left,
            new IrVariableReference(temporary, false, binary.Right.Category, default, source));

        Assert.True(IrEffects.Of(binary, Compilation).Writes.Memory);
        Assert.True(IrEffects.Of(moved, Compilation).Writes.IsEmpty);
    }

    // The members of a set in a fixed order
    private static string Normalize(string set) =>
        "{" + string.Join(", ", set.Trim('{', '}').Split(", ").OrderBy(static m => m, StringComparer.Ordinal)) + "}";

    // The effects of the result of the classified case name
    private static ExpressionEffects EffectsOfResult(string name) =>
        IrEffects.Of(IrTestCases.Result(IrClassifierTests.Classify(name)), Compilation);

    private static (ExpressionEffects Left, ExpressionEffects Right) Operands(string name)
    {
        var binary = (IrBinary)IrTestCases.Result(IrClassifierTests.Classify(name));
        return (IrEffects.Of(binary.Left, Compilation), IrEffects.Of(binary.Right, Compilation));
    }
}
