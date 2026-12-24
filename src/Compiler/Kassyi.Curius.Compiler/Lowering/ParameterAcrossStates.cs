using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Finds the parameters that the CPU state machine receives again on every resume and that a state reads after an
/// earlier state changed them, on the lowered state machine itself: a by-reference parameter bound to another variable
/// (<c>x = ref y</c>) and a changed by-value parameter of a <c>ref struct</c> type
/// (<see cref="LivenessRecorder.IsTrackedParameter"/>).
/// </summary>
/// <remarks>
/// <para>
/// [WHY] The change lasts only inside one call of the state function, through <c>goto case</c>. Lowering evaluates the
/// operands in front of a suspending call in an earlier state (<c>arr[(x = ref y).I] = Suspend() + x.I</c> binds
/// <c>x</c> before the call) and adds splits of its own (<c>Warp.ActiveMask()</c>), which the flow graph of the analyzer
/// does not show; the lowered body has all of them. <see cref="SpanAcrossStates"/> does the same for span locals.
/// </para>
/// <para>
/// A parameter is found when a change of it reaches a split (<c>__curius_state = n; return;</c>) through
/// <c>goto case</c> and state <c>n</c> reads it before replacing it, on some path through <c>goto case</c> and resumes.
/// A replacement ends a path up to the end of the branch or loop body that holds it; one in a form that is not known to
/// run always does not end any.
/// </para>
/// </remarks>
internal static class ParameterAcrossStates
{
    /// <summary>
    /// The parameters of <paramref name="method"/> whose change <paramref name="lowered"/> loses at a split, without the
    /// ones that the analyzer reports as CURI0039.
    /// </summary>
    /// <param name="lowered">The lowered state machine.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares <paramref name="method"/>.</param>
    /// <param name="method">The kernel or device function, or <see langword="null"/> when it is not known.</param>
    public static ImmutableArray<ParameterSyntax> Find(
        LoweredStateMachine lowered,
        SemanticModel? semanticModel,
        MethodDeclarationSyntax? method)
    {
        if (semanticModel is null || method is null ||
            semanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol ||
            lowered.LoweredBody.Statements.LastOrDefault() is not SwitchStatementSyntax body)
        {
            return ImmutableArray<ParameterSyntax>.Empty;
        }

        var lost = ImmutableArray.CreateBuilder<ISymbol>();
        symbol.Parameters
            .AsStackEnumerable()
            .Where(LivenessRecorder.IsTrackedParameter)
            .Where((body, semanticModel), static (p, s) => LosesChange(ReadStates(s.body, p, s.semanticModel)))
            .Select(static ISymbol (p) => p)
            .AddTo(lost);
        return lost.Count == 0
            ? ImmutableArray<ParameterSyntax>.Empty
            : RemoveReportedByAnalyzer(lost, semanticModel, method);
    }

    private static ImmutableArray<ParameterSyntax> RemoveReportedByAnalyzer(
        ImmutableArray<ISymbol>.Builder lost, SemanticModel semanticModel, MethodDeclarationSyntax method)
    {
        var reported = method.SyntaxTree == semanticModel.SyntaxTree &&
                       new MethodFlowGraph(semanticModel, method).TryGetLiveness(out var graph, out var liveness)
            ? CrossBarrierLiveness.FindLiveAcrossSplit(graph, liveness, lost)
            : new bool[lost.Count];
        var remaining = ImmutableArray.CreateBuilder<ParameterSyntax>(lost.Count);
        for (var i = 0; i < reported.Length; i++)
        {
            if (!reported[i] && lost[i].DeclaringSyntaxReferences is [var reference, ..] &&
                reference.GetSyntax() is ParameterSyntax declaration)
            {
                remaining.Add(declaration);
            }
        }

        return remaining.ToImmutable();
    }

    // What each state does with the parameter, in the order it runs
    private static Dictionary<int, ImmutableArray<(EventKind Kind, int Target)>.Builder> ReadStates(
        SwitchStatementSyntax body, IParameterSymbol parameter, SemanticModel semanticModel)
    {
        var labels = ReadLabels(body);
        var states = new Dictionary<int, ImmutableArray<(EventKind Kind, int Target)>.Builder>();
        foreach (var section in body.Sections)
        {
            if (section.Labels is [CaseSwitchLabelSyntax { Value: LiteralExpressionSyntax { Token.Value: int state } }])
            {
                var events = ImmutableArray.CreateBuilder<(EventKind Kind, int Target)>();
                new EventWalker(parameter, semanticModel, labels, events).Visit(section);
                states[state] = events;
            }
        }

        return states;
    }

    // The state that holds each label of the user: a goto from inside a switch of the user stays a goto, and its label
    // may be in another state
    private static ImmutableArray<(string Name, int State)> ReadLabels(SwitchStatementSyntax body)
    {
        var labels = ImmutableArray.CreateBuilder<(string Name, int State)>();
        foreach (var section in body.Sections)
        {
            if (section.Labels is [CaseSwitchLabelSyntax { Value: LiteralExpressionSyntax { Token.Value: int state } }])
            {
                foreach (var node in section.DescendantNodes())
                {
                    if (node is LabeledStatementSyntax labeled)
                    {
                        labels.Add((labeled.Identifier.ValueText, state));
                    }
                }
            }
        }

        return labels.ToImmutable();
    }

    // Whether a change reaches a split whose next state reads the parameter
    private static bool LosesChange(Dictionary<int, ImmutableArray<(EventKind Kind, int Target)>.Builder> states)
    {
        var live = FindLiveStates(states);
        if (live.Count == 0)
        {
            return false;
        }

        var changedIn = new HashSet<int>();
        bool grew;
        do
        {
            grew = false;
            foreach (var pair in states)
            {
                var changed = changedIn.Contains(pair.Key);
                foreach (var (kind, target) in pair.Value)
                {
                    switch (kind)
                    {
                        case EventKind.Change or EventKind.Replace:
                            changed = true;
                            break;
                        case EventKind.Resume when changed && live.Contains(target):
                            return true;
                        case EventKind.Jump when changed:
                            grew |= changedIn.Add(target);
                            break;
                    }
                }
            }
        } while (grew);

        return false;
    }

    // The states that read the parameter before they replace it, also through the states that follow them
    private static HashSet<int> FindLiveStates(
        Dictionary<int, ImmutableArray<(EventKind Kind, int Target)>.Builder> states)
    {
        var live = new HashSet<int>();
        bool grew;
        do
        {
            grew = false;
            foreach (var pair in states)
            {
                grew |= !live.Contains(pair.Key) && IsLive(pair.Value, live) && live.Add(pair.Key);
            }
        } while (grew);

        return live;
    }

    private static bool IsLive(ImmutableArray<(EventKind Kind, int Target)>.Builder events, HashSet<int> live)
    {
        // How many branches are open, and how many were when the parameter was replaced: leaving that branch undoes it
        var depth = 0;
        int? replacedAt = null;
        foreach (var (kind, target) in events)
        {
            switch (kind)
            {
                case EventKind.EnterBranch:
                    depth++;
                    break;
                case EventKind.LeaveBranch:
                    replacedAt = replacedAt == depth ? null : replacedAt;
                    depth--;
                    break;
                case EventKind.Replace:
                    replacedAt ??= depth;
                    break;
                case EventKind.Read when replacedAt is null:
                case EventKind.Jump or EventKind.Resume when replacedAt is null && live.Contains(target):
                    return true;
            }
        }

        return false;
    }

    private enum EventKind
    {
        /// <summary>The parameter is used as it is.</summary>
        Read,

        /// <summary>The parameter may no longer be what the caller passed.</summary>
        Change,

        /// <summary>Every run of the branch gives the parameter a new binding or value here.</summary>
        Replace,

        /// <summary>A <c>goto case</c>: the target runs in the same call of the state function.</summary>
        Jump,

        /// <summary>A split: the target runs in a later call, which receives the argument again.</summary>
        Resume,

        /// <summary>The start of a part that may not run: a branch, a loop body, a section of a switch.</summary>
        EnterBranch,

        /// <summary>The end of the part that the last open <see cref="EnterBranch"/> started.</summary>
        LeaveBranch
    }

    private sealed class EventWalker(IParameterSymbol parameter, SemanticModel semanticModel,
        ImmutableArray<(string Name, int State)> labels,
        ImmutableArray<(EventKind Kind, int Target)>.Builder events) : CSharpSyntaxWalker
    {
        private readonly bool _isByReference = parameter.RefKind != RefKind.None;

        private int _suspendingCallDepth;

        // Whether the walk is inside the section of the state, so that a further section is one of the user's switch
        private bool _isInState;

        // Whether the state holds a goto, which may lead past a replacement of the parameter
        private bool _hasJumpInside;

        // A statement that is not in the list of a block runs when the statement around it decides so
        public override void Visit(SyntaxNode? node)
        {
            var isBranch = node is StatementSyntax { Parent: not (BlockSyntax or SwitchSectionSyntax) } ||
                           (node is SwitchSectionSyntax && _isInState);
            _isInState |= node is SwitchSectionSyntax;
            if (isBranch)
            {
                events.Add((EventKind.EnterBranch, 0));
            }

            base.Visit(node);
            if (isBranch)
            {
                events.Add((EventKind.LeaveBranch, 0));
            }
        }

        public override void VisitSwitchSection(SwitchSectionSyntax node)
        {
            _hasJumpInside |= node.DescendantNodes()
                .AsStackEnumerable()
                .Any(static inner => inner is GotoStatementSyntax && inner.IsKind(SyntaxKind.GotoStatement));
            base.VisitSwitchSection(node);
        }

        // The statements after a jump or a return never run: lowering leaves a goto case behind the jump that ends a
        // state
        public override void VisitBlock(BlockSyntax node)
        {
            var isReached = true;
            foreach (var statement in node.Statements)
            {
                isReached |= statement is LabeledStatementSyntax;
                if (isReached)
                {
                    Visit(statement);
                    isReached = statement is not (GotoStatementSyntax or ReturnStatementSyntax);
                }
            }
        }

        public override void VisitGotoStatement(GotoStatementSyntax node)
        {
            if (node.IsKind(SyntaxKind.GotoCaseStatement) &&
                node.Expression is LiteralExpressionSyntax { Token.Value: int target })
            {
                events.Add((EventKind.Jump, target));
            }
            else if (node.Expression is IdentifierNameSyntax name)
            {
                // [WHY] A jump inside the state counts as one to its start, which covers every place it may lead to
                foreach (var (label, state) in labels)
                {
                    if (label == name.Identifier.ValueText)
                    {
                        events.Add((EventKind.Jump, state));
                    }
                }
            }

            base.VisitGotoStatement(node);
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var suspends = node.Expression is IdentifierNameSyntax
            {
                Identifier.ValueText: CuriusInternalNames.SuspendingCall.ResumeCall
            };
            _suspendingCallDepth += suspends ? 1 : 0;
            base.VisitInvocationExpression(node);
            _suspendingCallDepth -= suspends ? 1 : 0;
        }

        public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            if (node is
                {
                    Left: IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.StateMachine.State },
                    Right: LiteralExpressionSyntax { Token.Value: int target }
                })
            {
                events.Add((EventKind.Resume, target));
                return;
            }

            // The new value is evaluated before the parameter takes it
            if (node.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                node.Left.UnwrapParentheses() is IdentifierNameSyntax name && IsParameter(name) &&
                (!_isByReference || node.Right is RefExpressionSyntax))
            {
                Visit(node.Right);
                AddReplacement(node);
                return;
            }

            // (s, n) = (s.Slice(1), 2): the elements are assigned after all the values
            if (node.Left is TupleExpressionSyntax)
            {
                Visit(node.Right);
                Visit(node.Left);
                return;
            }

            base.VisitAssignmentExpression(node);
        }

        public override void VisitArgument(ArgumentSyntax node)
        {
            if (!_isByReference && node.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) &&
                node.Expression.UnwrapParentheses() is IdentifierNameSyntax name && IsParameter(name))
            {
                // The callee of a suspending call may write it and then split, which loses the value
                if (_suspendingCallDepth == 0 || !OutParameterSplit.IsWrittenBeforeASplit(node, semanticModel))
                {
                    AddReplacement(node);
                }
                else
                {
                    events.Add((EventKind.Change, 0));
                }

                return;
            }

            base.VisitArgument(node);
        }

        public override void VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (!IsParameter(node))
            {
                return;
            }

            if (!_isByReference && IsDeconstructionTarget(node))
            {
                AddReplacement(node);
                return;
            }

            events.Add((EventKind.Read, 0));

            // A by-reference parameter keeps its binding whatever is written through it
            if (!_isByReference &&
                (semanticModel.GetSafeOperation(node) is not { } use || ParameterChanges.MayChange(use)))
            {
                events.Add((EventKind.Change, 0));
            }
        }

        private void AddReplacement(SyntaxNode node) =>
            events.Add((!_hasJumpInside && RunsAlways(node) ? EventKind.Replace : EventKind.Change, 0));

        // A name that lowering made and that has no symbol counts as the parameter of the same name
        private bool IsParameter(IdentifierNameSyntax name) =>
            name.Identifier.ValueText == parameter.Name &&
            LoweringIdentity.ForReference(name, semanticModel).Symbol is var symbol &&
            (symbol is null || symbol.IsEqualTo(parameter.OriginalDefinition));

        // An element of the left side of (s, (n, m)) = <value>
        private static bool IsDeconstructionTarget(ExpressionSyntax node)
        {
            SyntaxNode current = node;
            while (current.Parent is ParenthesizedExpressionSyntax or ArgumentSyntax { Parent: TupleExpressionSyntax }
                   or TupleExpressionSyntax)
            {
                current = current.Parent;
            }

            return current is TupleExpressionSyntax && current.Parent is AssignmentExpressionSyntax assignment &&
                   assignment.Left == current;
        }

        // Whether the statement that holds node always evaluates it. A form that is not listed (an arm of a conditional,
        // the right side of && or ??, the header of a loop, a lambda) may not run
        private static bool RunsAlways(SyntaxNode node)
        {
            for (var current = node; current.Parent is { } parent; current = parent)
            {
                switch (parent)
                {
                    case ExpressionStatementSyntax or LocalDeclarationStatementSyntax or ReturnStatementSyntax:
                    case IfStatementSyntax branch when branch.Condition == current:
                        return true;
                    case BinaryExpressionSyntax binary when binary.Left == current ||
                                                            !binary.IsKind(SyntaxKind.LogicalAndExpression,
                                                                SyntaxKind.LogicalOrExpression,
                                                                SyntaxKind.CoalesceExpression):
                    case AssignmentExpressionSyntax assignment when
                        !assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                    case VariableDeclarationSyntax or VariableDeclaratorSyntax or EqualsValueClauseSyntax or
                        ParenthesizedExpressionSyntax or CastExpressionSyntax or
                        MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or BaseArgumentListSyntax or
                        ArgumentSyntax or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or
                        PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax or RefExpressionSyntax or
                        TupleExpressionSyntax:
                        continue;
                    default:
                        return false;
                }
            }

            return false;
        }
    }
}
