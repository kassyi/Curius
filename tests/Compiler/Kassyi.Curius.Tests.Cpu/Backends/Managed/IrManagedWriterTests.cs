#nullable enable
using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Ir.Bodies;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>
/// The managed writer on its own (<see cref="IrManagedBodyWriter"/>, <see cref="IrManagedStatementWriter"/>,
/// <see cref="IrManagedExpressionWriter"/>, <see cref="IrManagedLeafWriter"/>): the C# it builds for each statement
/// and leaf, and the error it raises for a node it does not spell.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrManagedWriterTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_IfElse_KeepsBothBranches() =>
        SyntaxAssert.Equivalent(["if (c) { return x; } else { return y; }"], Write("IfElse").Statements);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_IfWithoutBraces_KeepsTheBareBranch() =>
        SyntaxAssert.Equivalent(["if (c) return x;", "return y;"], Write("IfWithoutBraces").Statements);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_NestedBlocks_KeepTheirBraces() =>
        SyntaxAssert.Equivalent(["{ int y = x; { return y; } }"], Write("NestedBlocks").Statements);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_DeducedLocal_IsVar() =>
        SyntaxAssert.Equivalent(["var y = x;", "return y;"], Write("DeducedLocal").Statements);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_TwoDeclarators_AreOneDeclarationEach() =>
        SyntaxAssert.Equivalent(["int a = x;", "int b = a;", "return b;"], Write("TwoDeclarators").Statements);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_UninitializedLocal_HasNoInitializer() =>
        SyntaxAssert.Equivalent(["int unused;", "return x;"], Write("UninitializedLocal").Statements);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_StructLocal_IsTheQualifiedType() =>
        SyntaxAssert.Equivalent(["global::IrManagedCases.IrManagedStatementCases.Pair q = p;", "return q;"],
            Write("StructLocal").Statements);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_SystemInt32Local_IsTheKeyword() =>
        SyntaxAssert.Equivalent(["int y = x;", "return y;"], Write("SystemInt32Local").Statements);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_NativeIntegerLocal_IsTheQualifiedType() =>
        SyntaxAssert.Equivalent(["global::System.IntPtr n = p;", "return n;"], Write("NativeIntegerLocal").Statements);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_KeywordNames_AreVerbatim()
    {
        var block = Write("KeywordNames");

        SyntaxAssert.Equivalent(["int @int = @class;", "return @int;"], block.Statements);
        var declaration = Assert.IsType<LocalDeclarationStatementSyntax>(block.Statements[0]);
        Assert.Equal("@int", declaration.Declaration.Variables[0].Identifier.Text);
        var initializer = declaration.Declaration.Variables[0].Initializer?.Value;
        Assert.Equal("@class", Assert.IsType<IdentifierNameSyntax>(initializer).Identifier.Text);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_LongLiteral_KeepsTheText()
    {
        var block = Write("LongLiteral");

        var jump = Assert.IsType<ReturnStatementSyntax>(Assert.Single(block.Statements));
        Assert.Equal("0x1F_FFL", Assert.IsType<LiteralExpressionSyntax>(jump.Expression).Token.Text);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_VoidReturn_HasNoValue() =>
        SyntaxAssert.Equivalent(["if (c) { return; }"], Write("VoidReturn").Statements);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_ExpressionBodiedLiteral_IsABlockWithAReturn() =>
        SyntaxAssert.Equivalent(["return 7;"], Write("ExpressionBodiedLiteral").Statements);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_ManagedReturnParenthesized_KeepsTheParentheses() =>
        SyntaxAssert.Equivalent(["return ((x));"],
            Write(IrManagedInputs.Cases, IrManagedInputs.Type, "ManagedReturnParenthesized").Statements);

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_UnspelledExpression_Throws()
    {
        // The division has no row yet: written directly, the writer stops instead of writing a stand-in
        var front = IrManagedInputs.Front("ManagedDivideParameters");
        var decided = IrManagedInputs.Decided("ManagedDivideParameters");
        var body = new IrManagedBody(front, IrManagedInputs.Profile(), decided.Decided, decided.Decisions);

        Assert.Throws<InvalidOperationException>(() => IrManagedBodyWriter.Write(new IrManagedContext(body)));
    }

    private static BlockSyntax Write(string name) =>
        Write(IrManagedInputs.StatementCases, IrManagedInputs.StatementType, name);

    private static BlockSyntax Write(string cases, string type, string name)
    {
        var result = IrManagedInputs.Lower(cases, type, name);
        Assert.Equal(IrBodyIneligibility.None, result.Reason);
        var body = Assert.IsType<IrManagedBody>(result.Body);
        return IrManagedBodyWriter.Write(new IrManagedContext(body));
    }
}
