namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Splits a <c>using</c> of several variables into nested ones where a later initializer holds a split point, so that
/// the split stays inside the scope of the variables before it. C# defines the declaration as those nested
/// <c>using</c>s.
/// </summary>
internal sealed class UsingDeclaratorSplitter : CSharpSyntaxRewriter, IBlockLoweringPass
{
    /// <inheritdoc />
    public BlockSyntax Rewrite(BlockSyntax block) =>
        Visit(block) as BlockSyntax
        ?? throw new InvalidOperationException("Splitting using declarations removed the block.");

    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var visited = base.VisitBlock(node) as BlockSyntax ?? node;
        return visited.WithStatements(SplitDeclarations(visited.Statements));
    }

    public override SyntaxNode? VisitSwitchSection(SwitchSectionSyntax node)
    {
        var visited = base.VisitSwitchSection(node) as SwitchSectionSyntax ?? node;
        return visited.WithStatements(SplitDeclarations(visited.Statements));
    }

    // using (T a = e, b = f) <body>  ->  using (T a = e) { using (T b = f) <body> }
    public override SyntaxNode? VisitUsingStatement(UsingStatementSyntax node)
    {
        if (base.VisitUsingStatement(node) is not UsingStatementSyntax visited)
        {
            return null;
        }

        if (visited.Declaration is not { } declaration || !WaitsInLaterInitializer(declaration))
        {
            return visited;
        }

        var body = visited.Statement;
        for (var i = declaration.Variables.Count - 1; i >= 0; i--)
        {
            var nested = visited.WithDeclaration(Single(declaration, i)).WithStatement(body);
            body = i == 0 ? nested : SyntaxFactory.Block(nested);
        }

        return body;
    }

    // using T a = e, b = f;  ->  using T a = e; using T b = f;
    private static SyntaxList<StatementSyntax> SplitDeclarations(SyntaxList<StatementSyntax> statements)
    {
        for (var i = statements.Count - 1; i >= 0; i--)
        {
            if (!UsingCpuEmitter.TryGetUsingDeclaration(statements[i], out var declaration) ||
                !WaitsInLaterInitializer(declaration.Declaration))
            {
                continue;
            }

            var split = ImmutableArray.CreateBuilder<StatementSyntax>(declaration.Declaration.Variables.Count);
            for (var v = 0; v < declaration.Declaration.Variables.Count; v++)
            {
                var single = declaration.WithDeclaration(Single(declaration.Declaration, v));
                split.Add(v == 0 ? statements[i].ReplaceNode(declaration, single) : single);
            }

            statements = statements.ReplaceRange(statements[i], split);
        }

        return statements;
    }

    private static VariableDeclarationSyntax Single(VariableDeclarationSyntax declaration, int index) =>
        declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(declaration.Variables[index]));

    private static bool WaitsInLaterInitializer(VariableDeclarationSyntax declaration)
    {
        for (var i = 1; i < declaration.Variables.Count; i++)
        {
            if (BarrierHelper.ContainsPhaseBarrier(declaration.Variables[i]))
            {
                return true;
            }
        }

        return false;
    }
}
