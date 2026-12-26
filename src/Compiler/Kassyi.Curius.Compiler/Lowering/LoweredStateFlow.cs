using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Builds the flow graph of a lowered state machine for <see cref="SplitLiveness"/>: every jump, branch and operand
/// that may not run, and an edge from each split to the state that the resume enters. A derived class records what the
/// code does with the variables it follows (<see cref="Add"/>).
/// </summary>
/// <remarks>
/// [WHY] <see cref="StatementFlow"/> has one node for a whole statement. A variable may be replaced in the header of a
/// <c>for</c> loop or in an arm of a conditional expression, so this graph also has the branches inside a statement.
/// Lambdas and local functions are left out: C# lets none of them capture a by-reference parameter or a variable of a
/// <c>ref struct</c> type.
/// </remarks>
/// <param name="semanticModel">The semantic model of the tree that declares the kernel or device function.</param>
internal abstract class LoweredStateFlow(SemanticModel semanticModel) : LoweredStateWalker(semanticModel)
{
    private const int Unreachable = -1;

    private readonly ImmutableArray<ImmutableArray<LivenessEvent>.Builder>.Builder _events =
        ImmutableArray.CreateBuilder<ImmutableArray<LivenessEvent>.Builder>();

    private readonly ImmutableArray<ImmutableArray<int>.Builder>.Builder _successors =
        ImmutableArray.CreateBuilder<ImmutableArray<int>.Builder>();

    // The nodes that some edge leads to
    private readonly HashSet<int> _targets = [];
    private readonly Dictionary<int, int> _states = [];
    private readonly Dictionary<LabeledStatementSyntax, int> _labels = [];
    private readonly Dictionary<SyntaxNode, int> _breakTargets = [];
    private readonly Dictionary<SyntaxNode, int> _continueTargets = [];
    private readonly Dictionary<SwitchStatementSyntax, ImmutableArray<int>> _sections = [];

    // The node that the walk continues from
    private int _current = Unreachable;

    /// <summary>The solver of the graph, for <paramref name="keyCount"/> variables.</summary>
    protected SplitLiveness CreateSolver(int keyCount)
    {
        var successors = new ImmutableArray<int>[_successors.Count];
        for (var i = 0; i < successors.Length; i++)
        {
            successors[i] = _successors[i].ToImmutable();
        }

        return new SplitLiveness(keyCount, _events, successors);
    }

    /// <summary>Builds the graph of <paramref name="body"/>, the state switch.</summary>
    protected void Build(SwitchStatementSyntax body)
    {
        foreach (var section in body.Sections)
        {
            foreach (var label in section.Labels)
            {
                if (label is CaseSwitchLabelSyntax { Value: LiteralExpressionSyntax { Token.Value: int state } })
                {
                    _states[state] = AddNode();
                }
            }
        }

        foreach (var node in body.DescendantNodes(static n => !IsFunction(n)))
        {
            if (node is LabeledStatementSyntax labeled)
            {
                _labels[labeled] = AddNode();
            }
        }

        foreach (var section in body.Sections)
        {
            foreach (var label in section.Labels)
            {
                if (label is CaseSwitchLabelSyntax { Value: LiteralExpressionSyntax { Token.Value: int state } })
                {
                    Enter(_states[state]);
                }
            }

            VisitAll(section.Statements);
            _current = Unreachable;
        }
    }

    private static bool IsFunction(SyntaxNode node) =>
        node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax;

    private int AddNode()
    {
        _events.Add(ImmutableArray.CreateBuilder<LivenessEvent>());
        _successors.Add(ImmutableArray.CreateBuilder<int>());
        return _events.Count - 1;
    }

    /// <summary>Records what the code does at this place, unless the walk cannot reach it.</summary>
    protected void Add(LivenessEvent flowEvent)
    {
        if (_current != Unreachable)
        {
            _events[_current].Add(flowEvent);
        }
    }

    // An edge from the current node, which takes no more events
    private void AddEdgeTo(int node)
    {
        if (_current != Unreachable)
        {
            _successors[_current].Add(node);
            _targets.Add(node);
        }
    }

    // Goes to another node or on to the next place
    private void BranchTo(int node)
    {
        AddEdgeTo(node);
        Enter(AddNode());
    }

    private void JumpTo(int node)
    {
        AddEdgeTo(node);
        _current = Unreachable;
    }

    // Continues at a node that a later jump may also lead to
    private void Enter(int node)
    {
        AddEdgeTo(node);
        _current = node;
    }

    // Continues at a node that every jump to it precedes: without one, the code there never runs
    private void Meet(int node)
    {
        AddEdgeTo(node);
        _current = _targets.Contains(node) ? node : Unreachable;
    }

    // A jump whose target is not in the tree may lead anywhere
    private void JumpToAnyState()
    {
        foreach (var pair in _states)
        {
            AddEdgeTo(pair.Value);
        }

        _current = Unreachable;
    }

    private void VisitAll<T>(IEnumerable<T> nodes) where T : SyntaxNode
    {
        foreach (var node in nodes)
        {
            Visit(node);
        }
    }

    // An operand that may be left out
    private void VisitOptional(SyntaxNode node)
    {
        var end = AddNode();
        BranchTo(end);
        Visit(node);
        Meet(end);
    }

    private void VisitCondition(ExpressionSyntax condition, int whenTrue, int whenFalse)
    {
        if (SemanticModel.GetConstantCondition(condition) is { } constant)
        {
            JumpTo(constant ? whenTrue : whenFalse);
            return;
        }

        switch (condition.UnwrapParentheses())
        {
            case PrefixUnaryExpressionSyntax negation when negation.IsKind(SyntaxKind.LogicalNotExpression):
                VisitCondition(negation.Operand, whenFalse, whenTrue);
                break;
            case BinaryExpressionSyntax binary when IsShortCircuit(binary):
                var right = AddNode();
                var isAnd = binary.IsKind(SyntaxKind.LogicalAndExpression);
                VisitCondition(binary.Left, isAnd ? right : whenTrue, isAnd ? whenFalse : right);
                Meet(right);
                VisitCondition(binary.Right, whenTrue, whenFalse);
                break;
            case var other:
                Visit(other);
                AddEdgeTo(whenTrue);
                JumpTo(whenFalse);
                break;
        }
    }

    private static bool IsShortCircuit(BinaryExpressionSyntax node) =>
        node.IsKind(SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression);

    public override void VisitIfStatement(IfStatementSyntax node)
    {
        var then = AddNode();
        var otherwise = AddNode();
        var end = AddNode();
        VisitCondition(node.Condition, then, otherwise);
        Meet(then);
        Visit(node.Statement);
        JumpTo(end);
        Meet(otherwise);
        Visit(node.Else);
        Meet(end);
    }

    public override void VisitWhileStatement(WhileStatementSyntax node)
    {
        var head = AddNode();
        var body = AddNode();
        var end = AddNode();
        _continueTargets[node] = head;
        _breakTargets[node] = end;
        Enter(head);
        VisitCondition(node.Condition, body, end);
        Meet(body);
        Visit(node.Statement);
        JumpTo(head);
        Meet(end);
    }

    public override void VisitDoStatement(DoStatementSyntax node)
    {
        var body = AddNode();
        var test = AddNode();
        var end = AddNode();
        _continueTargets[node] = test;
        _breakTargets[node] = end;
        Enter(body);
        Visit(node.Statement);
        Meet(test);
        VisitCondition(node.Condition, body, end);
        Meet(end);
    }

    public override void VisitForStatement(ForStatementSyntax node)
    {
        var head = AddNode();
        var body = AddNode();
        var next = AddNode();
        var end = AddNode();
        _continueTargets[node] = next;
        _breakTargets[node] = end;
        Visit(node.Declaration);
        VisitAll(node.Initializers);
        Enter(head);
        if (node.Condition is { } condition)
        {
            VisitCondition(condition, body, end);
        }

        Meet(body);
        Visit(node.Statement);
        Meet(next);
        VisitAll(node.Incrementors);
        JumpTo(head);
        Meet(end);
    }

    public override void VisitForEachStatement(ForEachStatementSyntax node) => VisitForEach(node);

    public override void VisitForEachVariableStatement(ForEachVariableStatementSyntax node) => VisitForEach(node);

    private void VisitForEach(CommonForEachStatementSyntax node)
    {
        var head = AddNode();
        var end = AddNode();
        _continueTargets[node] = head;
        _breakTargets[node] = end;
        Visit(node.Expression);
        Enter(head);
        BranchTo(end);
        Visit(node.Statement);
        JumpTo(head);
        Meet(end);
    }

    public override void VisitSwitchStatement(SwitchStatementSyntax node)
    {
        var sections = ImmutableArray.CreateBuilder<int>(node.Sections.Count);
        foreach (var _ in node.Sections)
        {
            sections.Add(AddNode());
        }

        var end = AddNode();
        _sections[node] = sections.ToImmutable();
        _breakTargets[node] = end;
        Visit(node.Expression);
        VisitSwitchLabels(node, sections, end);
        for (var i = 0; i < sections.Count; i++)
        {
            Enter(sections[i]);
            VisitAll(node.Sections[i].Statements);
            _current = Unreachable;
        }

        Meet(end);
    }

    // The labels are tested in the order written, default last
    private void VisitSwitchLabels(SwitchStatementSyntax node, ImmutableArray<int>.Builder sections, int end)
    {
        var otherwise = StatementFlow.HasUnconditionalDefault(node) ? Unreachable : end;
        for (var i = 0; i < sections.Count; i++)
        {
            foreach (var label in node.Sections[i].Labels)
            {
                if (label is DefaultSwitchLabelSyntax)
                {
                    otherwise = sections[i];
                }
                else if (label is CasePatternSwitchLabelSyntax { WhenClause.Condition: { } guard })
                {
                    VisitOptionalGuard(guard, sections[i]);
                }
                else
                {
                    BranchTo(sections[i]);
                }
            }
        }

        if (otherwise != Unreachable)
        {
            AddEdgeTo(otherwise);
        }

        _current = Unreachable;
    }

    // A guard runs only when its pattern matches; the next label is tested when either fails
    private void VisitOptionalGuard(ExpressionSyntax guard, int whenTrue)
    {
        var next = AddNode();
        BranchTo(next);
        VisitCondition(guard, whenTrue, next);
        Meet(next);
    }

    public override void VisitSwitchExpression(SwitchExpressionSyntax node)
    {
        var end = AddNode();
        Visit(node.GoverningExpression);
        foreach (var arm in node.Arms)
        {
            var body = AddNode();
            var next = AddNode();
            if (arm.Pattern is not (DiscardPatternSyntax or VarPatternSyntax))
            {
                BranchTo(next);
            }

            if (arm.WhenClause is { } guard)
            {
                VisitCondition(guard.Condition, body, next);
            }

            Meet(body);
            Visit(arm.Expression);
            JumpTo(end);
            Meet(next);
        }

        // A value that no arm matches stops the thread
        _current = Unreachable;
        Meet(end);
    }

    public override void VisitLabeledStatement(LabeledStatementSyntax node)
    {
        Enter(_labels[node]);
        Visit(node.Statement);
    }

    public override void VisitBreakStatement(BreakStatementSyntax node) =>
        JumpOutOf(node, _breakTargets, loopOnly: false);

    public override void VisitContinueStatement(ContinueStatementSyntax node) =>
        JumpOutOf(node, _continueTargets, loopOnly: true);

    private void JumpOutOf(StatementSyntax jump, Dictionary<SyntaxNode, int> targets, bool loopOnly)
    {
        if (ReconvergenceSyntax.FindJumpTarget(jump, loopOnly) is { } statement &&
            targets.TryGetValue(statement, out var target))
        {
            JumpTo(target);
        }
        else
        {
            JumpToAnyState();
        }
    }

    public override void VisitReturnStatement(ReturnStatementSyntax node)
    {
        base.VisitReturnStatement(node);
        _current = Unreachable;
    }

    public override void VisitThrowStatement(ThrowStatementSyntax node)
    {
        base.VisitThrowStatement(node);
        _current = Unreachable;
    }

    public override void VisitThrowExpression(ThrowExpressionSyntax node)
    {
        base.VisitThrowExpression(node);
        _current = Unreachable;
    }

    public override void VisitGotoStatement(GotoStatementSyntax node)
    {
        if (node.IsKind(SyntaxKind.GotoStatement))
        {
            JumpToLabel(node);
        }
        else if (ReconvergenceSyntax.EnclosingSwitch(node) is { } inner &&
                 _sections.TryGetValue(inner, out var sections))
        {
            JumpToSection(node, inner, sections);
        }
        else if (node.Expression is LiteralExpressionSyntax { Token.Value: int state } &&
                 _states.TryGetValue(state, out var target))
        {
            JumpTo(target);
        }
        else
        {
            JumpToAnyState();
        }
    }

    private void JumpToLabel(GotoStatementSyntax node)
    {
        if (node.Expression is IdentifierNameSyntax { Identifier.ValueText: var name } &&
            ReconvergenceSyntax.FindLabel(node, name) is { } label && _labels.TryGetValue(label, out var target))
        {
            JumpTo(target);
        }
        else
        {
            JumpToAnyState();
        }
    }

    private void JumpToSection(GotoStatementSyntax node, SwitchStatementSyntax statement, ImmutableArray<int> sections)
    {
        var index = SwitchCaseLookup.CreateSectionLookup(statement, SemanticModel)(node);
        if (index >= 0)
        {
            AddEdgeTo(sections[index]);
        }
        else
        {
            foreach (var section in sections)
            {
                AddEdgeTo(section);
            }
        }

        _current = Unreachable;
    }

    public override void VisitConditionalExpression(ConditionalExpressionSyntax node)
    {
        var whenTrue = AddNode();
        var whenFalse = AddNode();
        var end = AddNode();
        VisitCondition(node.Condition, whenTrue, whenFalse);
        Meet(whenTrue);
        Visit(node.WhenTrue);
        JumpTo(end);
        Meet(whenFalse);
        Visit(node.WhenFalse);
        Meet(end);
    }

    public override void VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        if (IsShortCircuit(node))
        {
            var end = AddNode();
            VisitCondition(node, end, end);
            Meet(end);
        }
        else if (node.IsKind(SyntaxKind.CoalesceExpression))
        {
            Visit(node.Left);
            VisitOptional(node.Right);
        }
        else
        {
            base.VisitBinaryExpression(node);
        }
    }

    public override void VisitConditionalAccessExpression(ConditionalAccessExpressionSyntax node)
    {
        Visit(node.Expression);
        VisitOptional(node.WhenNotNull);
    }

    public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
    {
        if (node is
            {
                Left: IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.StateMachine.State },
                Right: LiteralExpressionSyntax { Token.Value: int state }
            })
        {
            AddSplit(state);
        }
        else if (node.Left is TupleExpressionSyntax)
        {
            // (s, n) = (s.Slice(1), 2): the elements are assigned after all the values
            Visit(node.Right);
            Visit(node.Left);
        }
        else if (node.IsKind(SyntaxKind.CoalesceAssignmentExpression))
        {
            Visit(node.Left);
            VisitOptional(node.Right);
        }
        else
        {
            base.VisitAssignmentExpression(node);
        }
    }

    // A resume runs the state in a later call
    private void AddSplit(int state)
    {
        Add(LivenessEvent.Split);
        if (_states.TryGetValue(state, out var next))
        {
            BranchTo(next);
        }
    }

    public override void VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node)
    {
    }

    public override void VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node)
    {
    }

    public override void VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node)
    {
    }

    public override void VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
    }
}
