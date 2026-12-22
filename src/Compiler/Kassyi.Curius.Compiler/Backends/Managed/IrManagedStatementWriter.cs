using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>Spells the IR statements as C# syntax, in the shape the user wrote them.</summary>
internal static class IrManagedStatementWriter
{
    /// <summary>Each of <paramref name="statements"/>, in order.</summary>
    /// <exception cref="InvalidOperationException">A statement is one the writer does not spell.</exception>
    public static SyntaxList<StatementSyntax> WriteStatements(ImmutableArray<IrStatement> statements,
        in IrManagedContext context)
    {
        var written = new StatementSyntax[statements.Length];
        for (var i = 0; i < statements.Length; i++)
        {
            written[i] = Write(statements[i], in context);
        }

        return SyntaxFactory.List(written);
    }

    /// <summary>
    /// <paramref name="statement"/> as C#. A block is a block with braces; any other statement is written bare, also
    /// as the branch of an <c>if</c> or the body of a <c>while</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The statement is one the writer does not spell.</exception>
    public static StatementSyntax Write(IrStatement statement, in IrManagedContext context) => statement switch
    {
        IrLocalDeclaration declaration => WriteDeclaration(declaration, in context),
        IrExpressionStatement expression =>
            SyntaxFactory.ExpressionStatement(IrManagedExpressionWriter.Write(expression.Expression, in context)),
        IrIf conditional => WriteIf(conditional, in context),
        IrWhile loop => WriteWhile(loop, in context),
        IrBlock block => WriteBlock(block, in context),
        IrReturn jump => WriteReturn(jump, in context),
        IrOpaqueStatement =>
            throw new InvalidOperationException("An opaque statement stops the body before the writer."),
        _ => throw new InvalidOperationException(
            $"The writer does not spell the statement at offset {statement.Source.Start}.")
    };

    // <type> <name> [= <initializer>];  with var for a deduced type
    private static LocalDeclarationStatementSyntax WriteDeclaration(IrLocalDeclaration declaration,
        in IrManagedContext context)
    {
        var variable = declaration.Variable;
        var type = declaration.DeducesType ? SyntaxFactory.IdentifierName("var") : variable.Type.ToCsharpTypeSyntax();
        var declarator = SyntaxFactory.VariableDeclarator(IrManagedNames.Identifier(variable));
        if (declaration.Initializer is { } initializer)
        {
            declarator = declarator.WithInitializer(
                SyntaxFactory.EqualsValueClause(IrManagedExpressionWriter.Write(initializer, in context)));
        }

        return SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(type, SyntaxFactory.SingletonSeparatedList(declarator)));
    }

    // if (<condition>) <then> [else <else>]; an else if is an if in the else branch
    private static IfStatementSyntax WriteIf(IrIf conditional, in IrManagedContext context)
    {
        var written = SyntaxFactory.IfStatement(IrManagedExpressionWriter.Write(conditional.Condition, in context),
            Write(conditional.Then, in context));
        return conditional.Else is { } otherwise
            ? written.WithElse(SyntaxFactory.ElseClause(Write(otherwise, in context)))
            : written;
    }

    // while (<condition>) <body>
    private static WhileStatementSyntax WriteWhile(IrWhile loop, in IrManagedContext context) =>
        SyntaxFactory.WhileStatement(IrManagedExpressionWriter.Write(loop.Condition, in context),
            Write(loop.Body, in context));

    // { <statements> }: a block inside a list keeps its braces, which are a scope in C#
    private static BlockSyntax WriteBlock(IrBlock block, in IrManagedContext context)
    {
        if (block.Source.Synthesized)
        {
            throw new InvalidOperationException("A synthesized block holds the declarators of one statement.");
        }

        return SyntaxFactory.Block(WriteStatements(block.Statements, in context));
    }

    // return; or return <value>;
    private static ReturnStatementSyntax WriteReturn(IrReturn jump, in IrManagedContext context) =>
        SyntaxFactory.ReturnStatement(jump.Value is { } value
            ? IrManagedExpressionWriter.Write(value, in context)
            : null);
}
