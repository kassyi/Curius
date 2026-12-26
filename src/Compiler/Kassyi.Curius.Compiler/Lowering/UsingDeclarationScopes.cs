using Kassyi.Curius.Compiler.Ir.Splitting;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Rewrites every <c>using</c> declaration of a block into a <c>using</c> statement over the rest of its block, in a
/// body lowered for the CPU, by the state machine and by the stack models (<see cref="AstLoweringPipeline"/>).
/// </summary>
/// <remarks>
/// [WHY] C# defines a <c>using</c> declaration as the <c>using</c> statement over the rest of its block (Roslyn lowers
/// the same way: <c>LocalRewriter_Block.VisitPossibleUsingDeclaration</c>), and C# forbids a <c>goto</c> across the
/// declaration (CS8648 / CS8649), so no label of the user changes its reachability; the gotos that the reconvergence
/// regions add then target a label after the <c>using</c> statement and never cross a declaration (C#) or enter a
/// <c>try</c> (C++). The state machine leaves a declaration whose scope holds a split point as it is: it cannot split
/// there, the analyzer reports the call on every model (CURI0003 or CURI0062), and a statement around the split would
/// only add errors of the generated C# to that report.
/// </remarks>
internal sealed class UsingDeclarationScopes : CSharpSyntaxRewriter, IBlockLoweringPass
{
    /// <summary>What the body is lowered for; the stacks can stop a thread in the scope.</summary>
    public IrSpillForm Form { get; init; } = IrSpillForm.Frame;

    /// <inheritdoc />
    public BlockSyntax Rewrite(BlockSyntax block) =>
        Visit(block) as BlockSyntax
        ?? throw new InvalidOperationException("Rewriting using declarations removed the block.");

    public override SyntaxNode VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => node;

    public override SyntaxNode VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => node;

    public override SyntaxNode VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => node;

    public override SyntaxNode VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) => node;

    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var visited = base.VisitBlock(node) as BlockSyntax ?? node;
        return visited.WithStatements(Wrap(visited.Statements, 0));
    }

    // { a; using var x = e; b; c; } -> { a; using (var x = e) { b; c; } }
    private SyntaxList<StatementSyntax> Wrap(SyntaxList<StatementSyntax> statements, int start)
    {
        for (var i = start; i < statements.Count; i++)
        {
            if (!UsingCpuEmitter.TryGetUsingDeclaration(statements[i], out var declaration) ||
                (Form == IrSpillForm.Frame && HoldsSplitPointAfter(statements, i)))
            {
                continue;
            }

            var rest = Wrap(statements, i + 1);
            var builder = ImmutableArray.CreateBuilder<StatementSyntax>(i - start + 1);
            for (var k = start; k < i; k++)
            {
                builder.Add(statements[k]);
            }

            builder.Add(ToUsingStatement(statements[i], declaration, SyntaxFactory.Block(rest)));
            return SyntaxFactory.List(builder.MoveToImmutable());
        }

        if (start == 0)
        {
            return statements;
        }

        var tail = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count - start);
        for (var k = start; k < statements.Count; k++)
        {
            tail.Add(statements[k]);
        }

        return SyntaxFactory.List(tail.MoveToImmutable());
    }

    private static bool HoldsSplitPointAfter(SyntaxList<StatementSyntax> statements, int index) =>
        statements
            .AsStackEnumerable()
            .Skip(index + 1)
            .Any(BarrierHelper.ContainsPhaseBarrier);

    // using (<declaration>) { <rest> }
    private static StatementSyntax ToUsingStatement(
        StatementSyntax statement,
        LocalDeclarationStatementSyntax declaration,
        BlockSyntax body) =>
        statement is LabeledStatementSyntax labeled
            ? labeled.WithStatement(ToUsingStatement(labeled.Statement, declaration, body))
            : SyntaxFactory.UsingStatement(
                    declaration.Declaration.WithoutTrivia(),
                    null,
                    body
                )
                .WithOriginalSpanFrom(declaration);
}
