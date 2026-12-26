namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The shared part of the lowering passes that flatten a statement holding a split point into the statement list
/// around it (<see cref="BranchRewriter"/>, <see cref="ForEachRewriter"/>, <see cref="LoopRewriter"/>): a block
/// without a phase barrier is left as it is, and a lowered statement that became a block is inlined into its parent
/// block.
/// </summary>
public abstract class SplitPointBlockRewriter : CSharpSyntaxRewriter, IBlockLoweringPass
{
    /// <summary>Rewrites the statements of <paramref name="block"/> that hold a phase barrier.</summary>
    public BlockSyntax Rewrite(BlockSyntax block) =>
        BarrierHelper.ContainsPhaseBarrier(block) ? (BlockSyntax)Visit(block) : block;

    public override SyntaxNode VisitBlock(BlockSyntax node)
    {
        var newStatements = ImmutableArray.CreateBuilder<StatementSyntax>(node.Statements.Count);

        foreach (var statement in node.Statements)
        {
            var visited = (StatementSyntax)Visit(statement);

            // [WHY] A statement other than a block (an if, a loop) only becomes a block when it holds a barrier and
            // was lowered. A block of the source is only inlined when it holds a barrier, so that its variable scope
            // is kept.
            if (visited is BlockSyntax nestedBlock &&
                (statement is not BlockSyntax || BarrierHelper.ContainsPhaseBarrier(statement)))
            {
                newStatements.AddRange(
                    statement is BlockSyntax or CheckedStatementSyntax or UnsafeStatementSyntax
                        ? KeepUsingScope(nestedBlock.Statements)
                        : nestedBlock.Statements);
            }
            else
            {
                newStatements.Add(visited);
            }
        }

        return SyntaxFactory.Block(newStatements);
    }

    // { <statements> using var x = ...; <rest> } -> <statements> { using var x = ...; <rest> }
    // [WHY] The scope of a using declaration ends with its block, where Dispose runs. A lowered if or loop ends with a
    // label, which ends the scope; a block of the source has nothing there. With a split point in <rest> the scope
    // cannot be kept, and the analyzer reports it (SplitPointPlacement.IsUsingScope)
    private static SyntaxList<StatementSyntax> KeepUsingScope(SyntaxList<StatementSyntax> statements)
    {
        var start = statements
            .AsStackEnumerable()
            .IndexOf(UsingTranspiler.IsUsingDeclaration);
        if (start < 0)
        {
            return statements;
        }

        var scope = SyntaxFactory.Block(statements
            .AsStackEnumerable()
            .Skip(start)
            .ToArray());
        return BarrierHelper.ContainsPhaseBarrier(scope)
            ? statements
            : SyntaxFactory.List(statements
                .AsStackEnumerable()
                .Take(start)
                .ToArray()
            ).Add(scope);
    }

    /// <summary>
    /// Adds the statements of <paramref name="statement"/> when it is a block, or the statement itself.
    /// </summary>
    protected static void AddInlined(ImmutableArray<StatementSyntax>.Builder statements, StatementSyntax statement)
    {
        if (statement is BlockSyntax block)
        {
            statements.AddRange(block.Statements);
        }
        else
        {
            statements.Add(statement);
        }
    }
}
