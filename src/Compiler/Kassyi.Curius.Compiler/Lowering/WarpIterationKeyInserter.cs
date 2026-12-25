namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Declares and advances the pass counters of the loops around the warp collectives of a method on the CPU paths, and marks
/// each collective and each call of a device function that reaches one with the counters that name its iteration
/// (<see cref="WarpIterationKeys"/>).
/// </summary>
/// <remarks>
/// [WHY] The keys do not decide which lanes meet. They only keep the check of the lanes that have exited from comparing two
/// passes, so one rule is enough: a lane never reaches a call twice with the same keys. A loop statement has a counter that
/// starts again in each pass of the loop around it. Every other cycle takes a jump back
/// (<see cref="JumpsBack"/>), and one counter of the method, which never starts again, counts those. Lanes that jumped back a
/// different number of times are then never compared, which can miss a report but never makes one for a correct kernel.
/// </remarks>
internal sealed class WarpIterationKeyInserter(WarpRendezvousCalls calls, SemanticModel? semanticModel)
    : CSharpSyntaxRewriter, IBlockLoweringPass
{
    // The number of each loop statement that holds a call, in source order: a loop before the ones nested in it
    private readonly Dictionary<StatementSyntax, int> _loops = new();
    private readonly Dictionary<InvocationExpressionSyntax, ImmutableArray<int>> _keys = new();
    private JumpsBack _jumps = JumpsBack.None;
    private int _jumpCounter = -1;

    /// <inheritdoc />
    public BlockSyntax Rewrite(BlockSyntax block)
    {
        if (!calls.Any || semanticModel == null)
        {
            return block;
        }

        var counterCount = Plan(block);
        var rewritten = Visit(block) as BlockSyntax ?? block;
        if (counterCount == 0)
        {
            return rewritten;
        }

        var declarations = ImmutableArray.CreateBuilder<StatementSyntax>(counterCount);
        for (var i = 0; i < counterCount; i++)
        {
            declarations.Add(WarpIterationKeys.DeclareCounter(i));
        }

        return rewritten.WithStatements(rewritten.Statements.InsertRange(0, declarations));
    }

    // Finds the calls of the body and numbers the loops around them; the number of the counters
    private int Plan(BlockSyntax block)
    {
        _loops.Clear();
        _keys.Clear();
        _jumps = JumpsBack.None;
        _jumpCounter = -1;
        var found = ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();
        var holding = new HashSet<StatementSyntax>();
        foreach (var node in block.DescendantNodes(static n => !CallableSyntax.IsNestedCallable(n)))
        {
            if (node is InvocationExpressionSyntax call && IsKeyedCall(call))
            {
                found.Add(call);
                holding.UnionWith(LoopsAround(call));
            }
        }

        if (found.Count == 0)
        {
            return 0;
        }

        foreach (var node in block.DescendantNodes(static n => !CallableSyntax.IsNestedCallable(n)))
        {
            if (node is StatementSyntax loop && holding.Contains(loop))
            {
                _loops.Add(loop, _loops.Count);
            }
        }

        var jumps = JumpsBack.Find(block);
        foreach (var call in found)
        {
            var keys = ImmutableArray.CreateBuilder<int>();
            foreach (var loop in LoopsAround(call))
            {
                keys.Add(_loops[loop]);
            }

            keys.Reverse();
            if (jumps.CanReturnTo(call))
            {
                _jumps = jumps;
                _jumpCounter = _loops.Count;
                keys.Add(_jumpCounter);
            }

            _keys[call] = keys.ToImmutable();
        }

        return _jumpCounter < 0 ? _loops.Count : _loops.Count + 1;
    }

    private bool IsKeyedCall(InvocationExpressionSyntax call) =>
        (BarrierHelper.IsWarpShuffle(call) || BarrierHelper.IsSuspendingCall(call)) && calls.Contains(call);

    // The loop statements around call in its callable, innermost first
    private static IEnumerable<StatementSyntax> LoopsAround(InvocationExpressionSyntax call)
    {
        for (var current = call.Parent; current != null && !CallableSyntax.IsNestedCallable(current); current = current.Parent)
        {
            if (current is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax)
            {
                yield return (StatementSyntax)current;
            }
        }
    }

    // A callable of its own has its own activation; its loops are not counted here
    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) => node;

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => node;

    public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => node;

    public override SyntaxNode? VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => node;

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var visited = base.VisitInvocationExpression(node);
        return visited is InvocationExpressionSyntax call && _keys.TryGetValue(node, out var counters)
            ? WarpIterationKeys.Annotate(call, counters)
            : visited;
    }

    // { ++<the counter of the jumps>; goto <label>; }. [WHY] At the jump and not at the label: the regions tell labels with
    // nothing between them as one place, which a statement behind each label would take apart
    public override SyntaxNode? VisitGotoStatement(GotoStatementSyntax node) =>
        _jumps.Contains(node)
            ? SyntaxFactory.Block(WarpIterationKeys.Advance(_jumpCounter), node)
            : base.VisitGotoStatement(node);

    public override SyntaxNode? VisitForStatement(ForStatementSyntax node) =>
        // Roslyn AST guarantees the rewritten child of a for statement is a for statement
        WithPassStart(node, (ForStatementSyntax)base.VisitForStatement(node)!,
            static loop => loop.Statement, static (loop, body) => loop.WithStatement(body));

    public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node) =>
        // Roslyn AST guarantees the rewritten child of a while statement is a while statement
        WithPassStart(node, (WhileStatementSyntax)base.VisitWhileStatement(node)!,
            static loop => loop.Statement, static (loop, body) => loop.WithStatement(body));

    public override SyntaxNode? VisitDoStatement(DoStatementSyntax node) =>
        // Roslyn AST guarantees the rewritten child of a do statement is a do statement
        WithPassStart(node, (DoStatementSyntax)base.VisitDoStatement(node)!,
            static loop => loop.Statement, static (loop, body) => loop.WithStatement(body));

    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node) =>
        // Roslyn AST guarantees the rewritten child of a foreach statement is a foreach statement
        WithPassStart(node, (ForEachStatementSyntax)base.VisitForEachStatement(node)!,
            static loop => loop.Statement, static (loop, body) => loop.WithStatement(body));

    public override SyntaxNode? VisitForEachVariableStatement(ForEachVariableStatementSyntax node) =>
        // Roslyn AST guarantees the rewritten child of a foreach statement is a foreach statement
        WithPassStart(node, (ForEachVariableStatementSyntax)base.VisitForEachVariableStatement(node)!,
            static loop => loop.Statement, static (loop, body) => loop.WithStatement(body));

    // for (...) { ++<its counter>; <the counter of each loop nested in it> = 0; <body> }
    private TLoop WithPassStart<TLoop>(TLoop original, TLoop loop, Func<TLoop, StatementSyntax> getBody,
        Func<TLoop, StatementSyntax, TLoop> withBody)
        where TLoop : StatementSyntax
    {
        if (!_loops.TryGetValue(original, out var number))
        {
            return loop;
        }

        var start = ImmutableArray.CreateBuilder<StatementSyntax>();
        start.Add(WarpIterationKeys.Advance(number));
        foreach (var node in original.DescendantNodes(static n => !CallableSyntax.IsNestedCallable(n)))
        {
            if (node is StatementSyntax nested && _loops.TryGetValue(nested, out var nestedNumber))
            {
                start.Add(WarpIterationKeys.Reset(nestedNumber));
            }
        }

        return withBody(loop, getBody(loop) is BlockSyntax block
            ? block.WithStatements(block.Statements.InsertRange(0, start))
            : SyntaxFactory.Block(start.ToImmutable().Add(getBody(loop))));
    }
}
