#nullable enable
using Kassyi.Curius.Compiler.Transpiler;

namespace Kassyi.Curius.Tests.Cpu.Transpiler.Managed;

/// <summary>
/// Unit tests for the parentheses that <see cref="ManagedStateMachineEmitter.ToSource"/> removes before it prints a
/// managed body: the lowering puts a temporary name where a call was, <c>(temp)!</c>, and the C# compiler reads
/// <c>(name)</c> followed by <c>!</c> or <c>with</c> as the start of a cast.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedPrintParenthesizerTests
{
    private static ParenthesizedExpressionSyntax Parenthesized(string name) =>
        SyntaxFactory.ParenthesizedExpression(SyntaxFactory.ParseExpression(name));

    private static ExpressionSyntax NullForgiving(ExpressionSyntax operand) =>
        SyntaxFactory.PostfixUnaryExpression(SyntaxKind.SuppressNullableWarningExpression, operand);

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("__curius_tmp", "__curius_tmp!")]
    [InlineData("__curius_warp_temp_0", "__curius_warp_temp_0!")]
    [InlineData("__curius_ctx.__curius_call_temp_1", "__curius_ctx.__curius_call_temp_1!")]
    public void ToSource_NameInParenthesesBeforeNullForgiving_DropsTheParentheses(string name, string expected) =>
        Assert.Equal(expected, ManagedStateMachineEmitter.ToSource(NullForgiving(Parenthesized(name))));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToSource_NameInParenthesesBeforeNullForgiving_ReadsBackAsThePostfixOperator()
    {
        var printed = ManagedStateMachineEmitter.ToSource(NullForgiving(Parenthesized("__curius_tmp")));

        var reread = SyntaxFactory.ParseExpression(printed);

        Assert.Equal(SyntaxKind.SuppressNullableWarningExpression, reread.Kind());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToSource_NameInParenthesesBeforeWith_DropsTheParenthesesAndReadsBackAsWith()
    {
        var initializer = SyntaxFactory.InitializerExpression(
            SyntaxKind.WithInitializerExpression,
            SyntaxFactory.SingletonSeparatedList<ExpressionSyntax>(SyntaxFactory.AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression,
                SyntaxFactory.IdentifierName("B"),
                SyntaxFactory.ParseExpression("3"))));
        var with = SyntaxFactory.WithExpression(Parenthesized("__curius_ctx.__curius_call_temp_1"), initializer);

        var printed = ManagedStateMachineEmitter.ToSource(with);

        // The initializer is printed on several lines, so the check reads the text back
        var reread = Assert.IsType<WithExpressionSyntax>(SyntaxFactory.ParseExpression(printed));
        Assert.Equal(SyntaxKind.SimpleMemberAccessExpression, reread.Expression.Kind());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToSource_NullForgivingNameFollowedByMemberAccess_DropsTheParentheses()
    {
        var access = SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            NullForgiving(Parenthesized("__curius_tmp")),
            SyntaxFactory.IdentifierName("A"));

        Assert.Equal("__curius_tmp!.A", ManagedStateMachineEmitter.ToSource(access));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SyntaxKind.PostIncrementExpression, "__curius_tmp++")]
    [InlineData(SyntaxKind.PostDecrementExpression, "__curius_tmp--")]
    public void ToSource_NameInParenthesesBeforeIncrementOrDecrement_DropsTheParentheses(
        SyntaxKind kind,
        string expected) =>
        Assert.Equal(
            expected,
            ManagedStateMachineEmitter.ToSource(SyntaxFactory.PostfixUnaryExpression(kind, Parenthesized("__curius_tmp"))));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ToSource_NameInParenthesesAsReceiverOfInvocationElementAndMember_DropsTheParentheses()
    {
        var invocation = SyntaxFactory.InvocationExpression(Parenthesized("__curius_callback"));
        var element = SyntaxFactory.ElementAccessExpression(
            Parenthesized("__curius_table"),
            SyntaxFactory.BracketedArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(SyntaxFactory.ParseExpression("0")))));
        var member = SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            Parenthesized("__curius_holder"),
            SyntaxFactory.IdentifierName("Field"));

        Assert.Equal("__curius_callback()", ManagedStateMachineEmitter.ToSource(invocation));
        Assert.Equal("__curius_table[0]", ManagedStateMachineEmitter.ToSource(element));
        Assert.Equal("__curius_holder.Field", ManagedStateMachineEmitter.ToSource(member));
    }

    // A name the user wrote is no temporary: the parentheses the user wrote stay, where a postfix operator, a call, an
    // element access or a member access follows, as in anywhere else
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("tmp")]
    [InlineData("a.b.c")]
    [InlineData("global::N.tmp")]
    [InlineData("Id<int>")]
    [InlineData("__curius_ctx.b")]
    public void ToSource_UserNameInParenthesesBeforeNullForgiving_KeepsTheParentheses(string name) =>
        Assert.Equal($"({name})!", ManagedStateMachineEmitter.ToSource(NullForgiving(Parenthesized(name))));

    // a < (b).C, d > (e) is two comparisons; with b.C unparenthesized it is the call of a generic method
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ToSource_UserMemberInParenthesesBeforeMemberAccess_KeepsTheParentheses()
    {
        var source = "M(a < (b).C, d > (e))";

        var printed = ManagedStateMachineEmitter.ToSource(SyntaxFactory.ParseExpression(source));

        Assert.Equal(source, printed);
        var call = Assert.IsType<InvocationExpressionSyntax>(SyntaxFactory.ParseExpression(printed));
        Assert.Equal(2, call.ArgumentList.Arguments.Count);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ToSource_NameInParenthesesAsLeftOperandOfBinary_KeepsTheParentheses()
    {
        // Without them "a < b > (c)" is read as the call of a generic method a<b>(c)
        var binary = SyntaxFactory.ParseExpression("(a) < b > (c)");

        var printed = ManagedStateMachineEmitter.ToSource(binary);

        Assert.Equal("(a) < b > (c)", printed);
        Assert.Equal(SyntaxKind.GreaterThanExpression, SyntaxFactory.ParseExpression(printed).Kind());
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("(tmp) + 1")]
    [InlineData("M((tmp))")]
    [InlineData("(tmp) ? 1 : 2")]
    [InlineData("(tmp) == 0")]
    [InlineData("(tmp)?.A")]
    public void ToSource_NameInParenthesesInAnotherPosition_KeepsTheParentheses(string source)
    {
        var printed = ManagedStateMachineEmitter.ToSource(SyntaxFactory.ParseExpression(source));

        Assert.Equal(source, printed);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("f()")]
    [InlineData("a + b")]
    [InlineData("a[0]")]
    public void ToSource_NonNameInParenthesesBeforeNullForgiving_KeepsTheParentheses(string inner)
    {
        var printed = ManagedStateMachineEmitter.ToSource(NullForgiving(Parenthesized(inner)));

        Assert.Equal($"({inner})!", printed);
    }
}
