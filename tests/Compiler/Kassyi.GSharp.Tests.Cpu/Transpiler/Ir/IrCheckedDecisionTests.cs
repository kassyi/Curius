#nullable enable
using Kassyi.GSharp.Compiler;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Kassyi.GSharp.Compiler.Semantics;
using Kassyi.GSharp.Compiler.Transpiler.Helpers;
using Microsoft.CodeAnalysis;
using Names = Kassyi.GSharp.Compiler.GSharpInternalNames.IntegerSemantics;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies that the IR decision pass reads a checked context as the syntax path does (#2265): the same Prelude function
/// and the same places, from the same facts of <see cref="IntegerSemantics"/>.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCheckedDecisionTests
{
    private const string TestCase = "Ir/IrCheckedDecisionCases.cs";
    private const string TypeName = "IrCheckedDecisionCases.Checked";

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("AddInt", Names.AddCheckedInt32)]
    [InlineData("AddUInt", Names.AddCheckedUInt32)]
    [InlineData("MultiplyLong", Names.MultiplyCheckedInt64)]
    public void Decide_CheckedArithmetic_TakesTheCheckedHelperAndTheOverflowSite(string name, string helper)
    {
        var decided = DecideMethod(name);
        Assert.Empty(IrDecisionInvariants.Verify(decided.Body));
        var binary = Assert.IsType<IrBinary>(AssignedValue(decided));

        var decision = binary.Decided;
        Assert.Equal(helper, decision.Helper);
        Assert.NotNull(decision.Site);
        Assert.Equal(OverflowCheck.TrapKind, decision.Site.Value.TrapKind);
        Assert.Equal(OverflowCheck.Message, decision.Site.Value.Message);
        Assert.Null(decision.SecondSite);
    }

    // mutant: IrExpressionBuilder reading the context of the project only (checked(a + b) takes the wrapping function)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Decide_UncheckedArithmetic_KeepsTheWrappingForms()
    {
        var wrapping = Assert.IsType<IrBinary>(AssignedValue(DecideMethod("AddIntUnchecked")));
        var plain = Assert.IsType<IrBinary>(AssignedValue(DecideMethod("AddUIntUnchecked")));

        Assert.Equal(Names.AddInt32, wrapping.Decided.Helper);
        Assert.Null(wrapping.Decided.Site);
        Assert.Null(plain.Decided.Helper);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Decide_CheckedDivisionByAnInt_TakesTheDivisorAndTheOverflowSite()
    {
        var binary = Assert.IsType<IrBinary>(AssignedValue(DecideMethod("DivideInt")));

        var decision = binary.Decided;
        Assert.Equal(Names.DivideCheckedInt32, decision.Helper);
        Assert.Equal(DivisorCheck.TrapKind, decision.Site?.TrapKind);
        Assert.Equal(OverflowCheck.TrapKind, decision.SecondSite?.TrapKind);
        // The managed path keeps the C# operator, which throws the OverflowException of a checked division
        Assert.Null(decision.ManagedDivision);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Decide_CheckedDivisionByMinusOne_TakesTheOverflowSiteOnly()
    {
        var binary = Assert.IsType<IrBinary>(AssignedValue(DecideMethod("DivideByMinusOne")));

        var decision = binary.Decided;
        Assert.Equal(Names.DivideOverflowInt32, decision.Helper);
        Assert.Equal(OverflowCheck.TrapKind, decision.Site?.TrapKind);
        Assert.Null(decision.SecondSite);
    }

    // mutant: IntegerOperationFacts.IsChecked(IBinaryOperation) without the remainder
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Decide_CheckedRemainderByAnInt_TakesTheCheckedRemainder()
    {
        var binary = Assert.IsType<IrBinary>(AssignedValue(DecideMethod("RemainderInt")));

        Assert.Equal(Names.RemainderCheckedInt32, binary.Decided.Helper);
        Assert.Null(binary.Decided.ManagedDivision);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Decide_CheckedNegation_TakesTheCheckedNegation()
    {
        var unary = Assert.IsType<IrUnary>(AssignedValue(DecideMethod("NegateInt")));

        Assert.Equal(Names.NegateCheckedInt32, unary.Decided.Helper);
        Assert.NotNull(unary.Decided.Site);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Decide_CheckedAddOfTwoBytes_KeepsTheOperator()
    {
        var binary = Assert.IsType<IrBinary>(AssignedValue(DecideMethod("AddBytes")));

        Assert.Null(binary.Decided.Helper);
    }

    private static IrMethod DecideMethod(string name)
    {
        var compilation = IrTestCases.Compile(TestCase);
        var built = IrTestCases.Build(TestCase, TypeName, name);
        return IrDecisions.Decide(built, IrDecisionTestContext.Create(compilation, built));
    }

    private static IrExpression AssignedValue(IrMethod method)
    {
        var statement = Assert.IsType<IrExpressionStatement>(IrTestCases.Statement(method, 0));
        var assignment = Assert.IsType<IrAssignment>(statement.Expression);
        return assignment.Value;
    }
}
