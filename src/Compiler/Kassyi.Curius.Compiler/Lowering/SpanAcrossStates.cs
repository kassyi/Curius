using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Compiler.Transpiler.Helpers.ResumeLocals;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Finds the span locals that the CPU state machine declares again on every resume (<see cref="ResumeLocals"/>) and
/// that a state reads before it writes them, on the lowered state machine itself.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] A span local is redeclared with its default value before the state switch on every resume, so it keeps a value
/// from one state into another only inside one call of the state function, through <c>goto case</c>. A state that a
/// resume enters (<c>__curius_state = n; return;</c>) and that reads the span before it declares or assigns it, or that
/// reaches such a read through <c>goto case</c> without writing the span, reads <c>default</c>. The analyzer's flow
/// graph misses the splits that lowering adds (the reconvergence points of <c>Warp.ActiveMask()</c>), the loops that
/// bring a state back, and a span that a suspending call writes through <c>out</c>; the lowered body has all of them.
/// Until the CPU paths keep a thread's stack, each one is CURI0039.
/// </para>
/// <para>
/// A write is a declaration or assignment of the whole local, or an <c>out</c> argument of a call that does not
/// suspend. The <c>out</c> argument of a suspending call is a write only when its callee does not split after writing
/// the parameter (<see cref="OutParameterSplit"/>); otherwise the callee wrote it in a state that does not run again
/// after the resume. A span that the analyzer reports as CURI0039 is left out
/// (<see cref="HeldRefLocal.IsReportedLive"/> makes the same split for <c>ref</c> locals).
/// </para>
/// <para>
/// [WHY] The copy that the lowering takes of a parameter for a by-value argument (<c>Read(c, c.Position = 9)</c>) needs
/// no value from an earlier state when only the resumes of that call read it again: the frame of the callee or of the
/// caller has the values that the call was made with, and the references in the parameter are the same as then
/// (<see cref="Analysis.KeptParameters.KeepsChanges"/>). The managed state machine takes it from the parameter again
/// (<see cref="LoweredStateMachine.ParameterCopies"/>). A resume that comes before the call would take the changes of the
/// arguments in between, so such a copy is reported.
/// </para>
/// </remarks>
internal static class SpanAcrossStates
{
    /// <summary>
    /// The declarators among <paramref name="lowered"/>'s context fields that carry a span from one state into another,
    /// and those that a resume takes from their parameter again instead.
    /// </summary>
    /// <param name="lowered">The lowered state machine.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares <paramref name="method"/>.</param>
    /// <param name="method">The kernel or device function, or <see langword="null"/> when it is not known.</param>
    public static (ImmutableArray<VariableDeclaratorSyntax> Carried,
        ImmutableArray<VariableDeclaratorSyntax> ParameterCopies) Find(
        LoweredStateMachine lowered,
        SemanticModel? semanticModel,
        MethodDeclarationSyntax? method)
    {
        if (semanticModel is null || lowered.LoweredBody.Statements.LastOrDefault() is not SwitchStatementSyntax body)
        {
            return (ImmutableArray<VariableDeclaratorSyntax>.Empty, ImmutableArray<VariableDeclaratorSyntax>.Empty);
        }

        var candidates = FindCandidates(lowered, semanticModel, method?.Identifier.ValueText ?? "");
        if (candidates.IsEmpty)
        {
            return (ImmutableArray<VariableDeclaratorSyntax>.Empty, ImmutableArray<VariableDeclaratorSyntax>.Empty);
        }

        var states = ReadStates(body, candidates, semanticModel);
        var entries = FindResumeEntries(body);
        var carried = ImmutableArray.CreateBuilder<VariableDeclaratorSyntax>(candidates.Length);
        var copies = ImmutableArray.CreateBuilder<VariableDeclaratorSyntax>();
        foreach (var (key, field) in candidates)
        {
            var live = FindLiveStates(key, states);
            live.IntersectWith(entries);
            if (live.Count == 0)
            {
                continue;
            }

            var isCopy = IsCopyOfKeptParameter(field, semanticModel) && IsReadOnlyByOneCall(key, states, live);
            (isCopy ? copies : carried).Add(field);
        }

        return (RemoveReportedByAnalyzer(carried, semanticModel, method), copies.ToImmutable());
    }

    // Whether the lowering made the local as a copy of a parameter that has every change of it after a split
    private static bool IsCopyOfKeptParameter(VariableDeclaratorSyntax field, SemanticModel semanticModel) =>
        field.HasAnnotations(LoweringAnnotations.ArgumentTempAnnotationKind) &&
        field.Initializer?.Value is IdentifierNameSyntax source &&
        semanticModel.GetSymbol(source) is IParameterSymbol { RefKind: RefKind.None } parameter &&
        KeptParameters.KeepsChanges(parameter, semanticModel.Compilation);

    // Whether every read of the local is a by-value argument of the suspending call of one state, the only one of the
    // states that a resume enters from which the local is read. The call has that state for itself, so only its own
    // resumes enter it
    private static bool IsReadOnlyByOneCall(DeclarationKey key, Dictionary<int, StateEvents> states,
        HashSet<int> liveEntries)
    {
        if (liveEntries.Count != 1)
        {
            return false;
        }

        foreach (var pair in states)
        {
            if (!pair.Value.IsReadOnlyAsArgument(key, isCallState: liveEntries.Contains(pair.Key)))
            {
                return false;
            }
        }

        return true;
    }

    // The hoisted locals that are redeclared on every resume and are ref structs (not ref locals or pointers)
    private static ImmutableArray<(DeclarationKey Key, VariableDeclaratorSyntax Field)> FindCandidates(
        LoweredStateMachine lowered,
        SemanticModel semanticModel,
        string kernelName)
    {
        // At most one candidate for each context field
        var candidates = ImmutableArray.CreateBuilder<(DeclarationKey Key, VariableDeclaratorSyntax Field)>(
            lowered.ContextFields.Count);
        foreach (var field in lowered.ContextFields)
        {
            if (field.Parent is VariableDeclarationSyntax declaration && RefLocalLiveness.IsRefType(declaration.Type))
            {
                continue;
            }

            var type = HoistedFieldTypeResolver.Resolve(field, semanticModel, kernelName);
            if (type.IsRefLikeType && ResumeLocals.IsRedeclared(field, type, sharedMemoryInFrame: true))
            {
                candidates.Add((LoweringIdentity.ForDeclaration(field, semanticModel), field));
            }
        }

        return candidates.ToImmutable();
    }

    // The states that some resume enters: the numbers that the state function stores before it returns
    private static HashSet<int> FindResumeEntries(SwitchStatementSyntax body)
    {
        var entries = new HashSet<int>();
        foreach (var node in body.DescendantNodes())
        {
            if (node is AssignmentExpressionSyntax
                {
                    Left: IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.StateMachine.State },
                    Right: LiteralExpressionSyntax { Token.Value: int state }
                })
            {
                entries.Add(state);
            }
        }

        return entries;
    }

    // What each state does with each candidate, in the order it runs
    private static Dictionary<int, StateEvents> ReadStates(SwitchStatementSyntax body,
        ImmutableArray<(DeclarationKey Key, VariableDeclaratorSyntax Field)> candidates, SemanticModel semanticModel)
    {
        var keys = new HashSet<DeclarationKey>();
        foreach (var (key, _) in candidates)
        {
            keys.Add(key);
        }

        var states = new Dictionary<int, StateEvents>();
        foreach (var section in body.Sections)
        {
            if (section.Labels is not
                [CaseSwitchLabelSyntax { Value: LiteralExpressionSyntax { Token.Value: int state } }])
            {
                continue;
            }

            var events = new StateEvents();
            new EventWalker(keys, semanticModel, events).Visit(section);
            states[state] = events;
        }

        return states;
    }

    // The states that read the local before writing it, directly or through goto case
    private static HashSet<int> FindLiveStates(DeclarationKey key, Dictionary<int, StateEvents> states)
    {
        var live = new HashSet<int>();
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var pair in states)
            {
                if (!live.Contains(pair.Key) && pair.Value.IsLiveIn(key, live))
                {
                    live.Add(pair.Key);
                    changed = true;
                }
            }
        }

        return live;
    }

    // Leaves out the spans that the analyzer reports as CURI0039 itself: a local of a declaration statement that is live
    // after a split
    private static ImmutableArray<VariableDeclaratorSyntax> RemoveReportedByAnalyzer(
        ImmutableArray<VariableDeclaratorSyntax>.Builder carried, SemanticModel semanticModel,
        MethodDeclarationSyntax? method)
    {
        if (carried.Count == 0 || method is null || method.SyntaxTree != semanticModel.SyntaxTree ||
            !new MethodFlowGraph(semanticModel, method).TryGetLiveness(out var graph, out var liveness))
        {
            return carried.ToImmutable();
        }

        var (symbols, analyzed) = CollectTrackedLocals(carried, semanticModel);
        var reported = FindReportedByAnalyzer(graph, liveness, symbols, analyzed);
        var remaining = ImmutableArray.CreateBuilder<VariableDeclaratorSyntax>(carried.Count);
        foreach (var field in carried)
        {
            if (!reported.Contains(field))
            {
                remaining.Add(field);
            }
        }

        return remaining.ToImmutable();
    }

    // The carried spans that the analyzer tracks (a local of a declaration statement), with their symbols
    private static (ImmutableArray<ISymbol>.Builder Symbols, ImmutableArray<VariableDeclaratorSyntax>.Builder Fields)
        CollectTrackedLocals(ImmutableArray<VariableDeclaratorSyntax>.Builder carried, SemanticModel semanticModel)
    {
        // At most one tracked local for each carried field; the two lists stay in step for FindLiveAcrossSplit
        var symbols = ImmutableArray.CreateBuilder<ISymbol>(carried.Count);
        var fields = ImmutableArray.CreateBuilder<VariableDeclaratorSyntax>(carried.Count);
        foreach (var field in carried)
        {
            if (LoweringIdentity.ForDeclaration(field, semanticModel).Symbol is ILocalSymbol
                {
                    DeclaringSyntaxReferences: [var reference]
                } local && reference.GetSyntax() is VariableDeclaratorSyntax)
            {
                symbols.Add(local);
                fields.Add(field);
            }
        }

        return (symbols, fields);
    }

    // The fields whose symbol is live after a split of the flow graph: the ones that CURI0039 of the analyzer reports
    private static HashSet<VariableDeclaratorSyntax> FindReportedByAnalyzer(SplicedFlowGraph graph,
        LivenessRecorder liveness, ImmutableArray<ISymbol>.Builder symbols,
        ImmutableArray<VariableDeclaratorSyntax>.Builder fields)
    {
        var reported = new HashSet<VariableDeclaratorSyntax>();
        if (symbols.Count == 0)
        {
            return reported;
        }

        var live = CrossBarrierLiveness.FindLiveAcrossSplit(graph, liveness, symbols);
        for (var i = 0; i < live.Length; i++)
        {
            if (live[i])
            {
                reported.Add(fields[i]);
            }
        }

        return reported;
    }

    private enum LocalAccess
    {
        Read,
        PassedToSuspendingCall,
        Write
    }

    // The reads, writes and jumps of one state, in the order they run: a jump records how many accesses precede it, so
    // that the writes before it can be told from the writes after it
    private sealed class StateEvents
    {
        // Created by the first access or jump: most states have none of one of the two
        private ImmutableArray<(DeclarationKey Key, LocalAccess Access)>.Builder? _accesses;
        private ImmutableArray<(int Target, int AccessCount)>.Builder? _jumps;

        public void AddAccess(DeclarationKey key, LocalAccess access) =>
            (_accesses ??= ImmutableArray.CreateBuilder<(DeclarationKey Key, LocalAccess Access)>()).Add((key, access));

        public void AddJump(int target) =>
            (_jumps ??= ImmutableArray.CreateBuilder<(int Target, int AccessCount)>())
                .Add((target, _accesses?.Count ?? 0));

        // Whether the state reads the local only as a by-value argument of its suspending call, or not at all when it is
        // not the state of the call
        public bool IsReadOnlyAsArgument(DeclarationKey key, bool isCallState)
        {
            if (_accesses is null)
            {
                return true;
            }

            foreach (var (accessed, access) in _accesses)
            {
                if (accessed.Equals(key) && access != LocalAccess.Write &&
                    !(isCallState && access == LocalAccess.PassedToSuspendingCall))
                {
                    return false;
                }
            }

            return true;
        }

        // Whether entering the state with the local unset reaches a read of it before a write: its own read comes
        // first, or a goto case that no write precedes leads to a state that is live
        public bool IsLiveIn(DeclarationKey key, HashSet<int> live)
        {
            var accesses = _accesses;
            var jumps = _jumps;
            var accessCount = accesses?.Count ?? 0;
            var written = false;
            var next = 0;
            for (var i = 0; i <= accessCount; i++)
            {
                while (jumps is not null && next < jumps.Count && jumps[next].AccessCount == i)
                {
                    if (!written && live.Contains(jumps[next].Target))
                    {
                        return true;
                    }

                    next++;
                }

                if (accesses is null || i == accessCount || !accesses[i].Key.Equals(key))
                {
                    continue;
                }

                if (accesses[i].Access != LocalAccess.Write)
                {
                    return !written;
                }

                written = true;
            }

            return false;
        }
    }

    private sealed class EventWalker(HashSet<DeclarationKey> keys, SemanticModel semanticModel, StateEvents events)
        : LoweredStateWalker(semanticModel)
    {
        // The statements after a jump or a return never run: lowering leaves a goto case behind the jump that ends a
        // state
        public override void VisitBlock(BlockSyntax node)
        {
            foreach (var statement in node.Statements)
            {
                Visit(statement);
                if (statement is GotoStatementSyntax or ReturnStatementSyntax)
                {
                    return;
                }
            }
        }

        public override void VisitGotoStatement(GotoStatementSyntax node)
        {
            if (node.IsKind(SyntaxKind.GotoCaseStatement) &&
                node.Expression is LiteralExpressionSyntax { Token.Value: int target })
            {
                events.AddJump(target);
            }

            base.VisitGotoStatement(node);
        }

        // The value is evaluated before the local is written
        public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.SimpleAssignmentExpression) && TryGetKey(node.Left) is { } key)
            {
                Visit(node.Right);
                events.AddAccess(key, LocalAccess.Write);
                return;
            }

            base.VisitAssignmentExpression(node);
        }

        public override void VisitArgument(ArgumentSyntax node)
        {
            if (node.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && TryGetKey(node.Expression) is { } key)
            {
                if (KeepsOutValue(node))
                {
                    events.AddAccess(key, LocalAccess.Write);
                }

                return;
            }

            if (IsArgumentOfSuspendingCall(node) && node.RefKindKeyword.IsKind(SyntaxKind.None) &&
                TryGetKey(node.Expression) is { } passed)
            {
                events.AddAccess(passed, LocalAccess.PassedToSuspendingCall);
                return;
            }

            base.VisitArgument(node);
        }

        public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (TryGetKey(node) is { } key)
            {
                events.AddAccess(key, LocalAccess.Read);
                return;
            }

            base.VisitMemberAccessExpression(node);
        }

        // <ctx>-><local> when <local> is a candidate: a local of the source, or a temporary of the lowering, which has no
        // symbol and is known by its name
        private DeclarationKey? TryGetKey(ExpressionSyntax expression)
        {
            if (expression is not MemberAccessExpressionSyntax access ||
                !ContextLocalRewriter.IsContextPointerAccess(access))
            {
                return null;
            }

            var key = LoweringIdentity.ForReference(access.Name, SemanticModel);
            return keys.Contains(key) ? key : null;
        }
    }
}
