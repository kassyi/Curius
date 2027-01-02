using System.Globalization;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Turns a <c>using</c> statement whose body starts with split points into the flat form of the state machine: the
/// variable becomes a plain local, a marker opens its scope, and a last <c>using</c> without a split point closes it.
/// </summary>
/// <remarks>
/// <code>
/// using (T a = e) { S1; split; S2; }  ->  T a = e; __curius_using_open(a); S1; split; [last] using (a) { S2; }
/// </code>
/// <see cref="Nest"/> then writes each state: what a state runs between the marker and its end goes into a <c>using</c>
/// that disposes on a failure only, and the state of the last <c>using</c> disposes in every case.
/// </remarks>
internal sealed class UsingAcrossStates(SemanticModel? semanticModel, LoweringTempNames names)
    : CSharpSyntaxRewriter, IBlockLoweringPass
{
    private const string AnnotationKind = "CuriusUsingPart";
    private const string LevelKind = "CuriusUsingLevel";
    private const string KeptKind = "CuriusUsingKept";
    private static readonly SyntaxAnnotation s_open = new(AnnotationKind, "Open");
    private static readonly SyntaxAnnotation s_last = new(AnnotationKind, "Last");
    private static readonly SyntaxAnnotation s_failure = new(AnnotationKind, "Failure");
    private static readonly SyntaxAnnotation s_scope = new(AnnotationKind, "Scope");

    /// <summary>Whether the <c>using</c> disposes a variable that is declared already, on a failure only.</summary>
    public static bool IsFailureOnly(UsingStatementSyntax node) => node.HasAnnotation(s_failure);

    /// <summary>
    /// Whether the <c>using</c> disposes a variable that is declared already, when control leaves it.
    /// </summary>
    public static bool IsScope(UsingStatementSyntax node) => node.HasAnnotation(s_scope);

    /// <summary>The type of the variable of such a <c>using</c>.</summary>
    public static ITypeSymbol? GetResourceType(ExpressionSyntax resource, SemanticModel model)
    {
        var name = resource is MemberAccessExpressionSyntax access ? access.Name : resource as SimpleNameSyntax;
        return name is null ? null : (LoweringIdentity.ForReference(name, model).Symbol as ILocalSymbol)?.Type;
    }

    /// <inheritdoc />
    public BlockSyntax Rewrite(BlockSyntax block) =>
        Visit(block) as BlockSyntax
        ?? throw new InvalidOperationException("Flattening using statements removed the block.");

    public override SyntaxNode? VisitUsingStatement(UsingStatementSyntax node)
    {
        if (!BarrierHelper.ContainsPhaseBarrier(node.Statement))
        {
            return base.VisitUsingStatement(node);
        }

        if (node.Declaration is null)
        {
            return node;
        }

        var flat = ImmutableArray.CreateBuilder<StatementSyntax>();
        var last = Flatten(node, node.Declaration, flat);
        flat.Add(last);
        return DeclareSharedVariables(SyntaxFactory.Block(flat));
    }

    // [WHY] Only inside the statements that a later pass flattens: any other one keeps its statements inside, where
    // NestSections finds no marker. A split point in it is reported (CURI0003, CURI0043, CURI0062), so its using
    // statements stay as they are and add no error of their own
    public override SyntaxNode? Visit(SyntaxNode? node) =>
        node is AnonymousFunctionExpressionSyntax || (node is StatementSyntax statement && !IsFlattened(statement))
            ? node
            : base.Visit(node);

    private bool IsFlattened(StatementSyntax statement) => statement switch
    {
        BlockSyntax or IfStatementSyntax or CheckedStatementSyntax or UnsafeStatementSyntax => true,
        WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or ForEachStatementSyntax => true,
        UsingStatementSyntax => true,
        SwitchStatementSyntax node => !SwitchStatementFlattener.IsKept(node, semanticModel),
        _ => false
    };

    private StatementSyntax FlattenNested(StatementSyntax statement) =>
        Visit(statement) as StatementSyntax
        ?? throw new InvalidOperationException("Flattening using statements removed a statement.");

    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var visited = base.VisitBlock(node) as BlockSyntax ?? node;
        return DeclareSharedVariables(visited, acrossSplitsOnly: true);
    }

    public override SyntaxNode? VisitSwitchSection(SwitchSectionSyntax node) =>
        base.VisitSwitchSection(node) is SwitchSectionSyntax visited
            ? visited.WithStatements(DeclareSharedVariables(SyntaxFactory.Block(visited.Statements),
                acrossSplitsOnly: true).Statements)
            : node;

    // [WHY] The out and pattern variables of an expression are no declarators, which alone move into the frame. One
    // that a later statement reads is declared in front of the statement that assigns it: in a block that a later pass
    // flattens, only when a split point is between the two
    private BlockSyntax DeclareSharedVariables(BlockSyntax block, bool acrossSplitsOnly = false)
    {
        if (acrossSplitsOnly && !BarrierHelper.ContainsPhaseBarrier(block))
        {
            return block;
        }

        var plan = new LocalMovePlan();
        var scopes = new UsingDeclarationScopes(semanticModel, movesFunctions: true, names);
        for (var i = 0; i < block.Statements.Count - 1; i++)
        {
            foreach (var node in block.Statements[i].DescendantNodes(static n =>
                         n is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)))
            {
                if (node is SingleVariableDesignationSyntax && !plan.ByDeclaration.ContainsKey(node) &&
                    IsReadAfter(block, i, LoweringIdentity.ForDeclaration(node, semanticModel), acrossSplitsOnly))
                {
                    scopes.TryAddMoves(node, block.Statements[i], plan);
                }
            }
        }

        return plan.ByDeclaration.Count == 0 ? block : LocalDeclarationMover.Rewrite(block, plan, names);
    }

    private bool IsReadAfter(BlockSyntax block, int index, DeclarationKey key, bool acrossSplitsOnly)
    {
        var counts = !acrossSplitsOnly;
        for (var i = index + 1; i < block.Statements.Count; i++)
        {
            counts |= BarrierHelper.ContainsPhaseBarrier(block.Statements[i]);
            if (counts && StateMachineLocalFunctions.FindReferences(block.Statements[i], semanticModel).Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    // Adds the statements of the body to flat and returns the using that ends the scope
    private UsingStatementSyntax Flatten(UsingStatementSyntax node, VariableDeclarationSyntax declaration,
        ImmutableArray<StatementSyntax>.Builder flat)
    {
        if (declaration.Variables.Count > 1)
        {
            // using (T a = e, b = f) S  ->  using (T a = e) { using (T b = f) S }
            var rest = node.WithDeclaration(declaration.WithVariables(declaration.Variables.RemoveAt(0)));
            declaration = declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(declaration.Variables[0]));
            node = node.WithDeclaration(declaration).WithStatement(SyntaxFactory.Block(rest));
        }

        var variable = declaration.Variables[0];
        var resource = SyntaxFactory.IdentifierName(variable.Identifier.WithoutTrivia())
            .WithOriginalSpanFrom(variable);
        flat.Add(SyntaxFactory.LocalDeclarationStatement(declaration).WithOriginalSpanFrom(node));
        flat.Add(SyntaxFactory.ExpressionStatement(SyntaxFactory.InvocationExpression(
                SyntaxFactory.IdentifierName(CuriusInternalNames.Using.OpenMarker),
                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(resource)))))
            .WithAdditionalAnnotations(s_open));

        // [WHY] The whole body, also what follows its last split point: a label there is the target of a jump from an
        // earlier state, which only finds labels at the top of a state
        if (node.Statement is BlockSyntax block)
        {
            foreach (var statement in block.Statements)
            {
                flat.Add(FlattenNested(statement));
            }
        }
        else
        {
            flat.Add(FlattenNested(node.Statement));
        }

        return SyntaxFactory.UsingStatement(null, resource, SyntaxFactory.Block())
            .WithOriginalSpanFrom(node)
            .WithAdditionalAnnotations(s_last);
    }

    /// <summary>
    /// The sections of the state machine with the statements of each state nested into a <c>using</c> per open
    /// variable.
    /// </summary>
    /// <remarks>
    /// [WHY] A jump to another state disposes the variables that are not open where that state starts, and no others: a
    /// thread that suspends or goes round a loop inside the scope has not left it, one that returns or continues a loop
    /// around the scope has. So the variables open at the start of every state are found first, and each jump between
    /// states says how many of them it keeps open. A jump that says nothing leaves every scope.
    /// </remarks>
    public static void NestSections(IReadOnlyList<StateSection> sections, SemanticModel? semanticModel)
    {
        ThrowIfMarkerInside(sections);
        if (!sections.AsStackEnumerable().Any(static section => section.Statements
                .AsStackEnumerable()
                .Any(static statement => statement.HasAnnotation(s_open))))
        {
            return;
        }

        // The variables open where each state and each label at the top of a state starts, outermost first
        var atState = new Dictionary<int, ImmutableArray<ExpressionSyntax>>();
        var atLabel = new Dictionary<DeclarationKey, (ImmutableArray<ExpressionSyntax> Open, bool StartsState)>();
        var open = ImmutableArray<ExpressionSyntax>.Empty;
        foreach (var section in sections)
        {
            atState[section.State] = open;
            section.Open = open;
            if (section.Label is { } kept)
            {
                atLabel[LoweringIdentity.ForDeclaration(kept, semanticModel)] = (open, true);
            }

            foreach (var statement in section.Statements)
            {
                for (var label = statement as LabeledStatementSyntax; label is not null;
                     label = label.Statement as LabeledStatementSyntax)
                {
                    atLabel[LoweringIdentity.ForDeclaration(label, semanticModel)] = (open, false);
                }

                open = OpenAfter(statement, open);
            }
        }

        if (open.Length > 0)
        {
            throw new InvalidOperationException("Curius: internal error: the scope of a using never closes " +
                                                "(please report this Curius bug).");
        }

        foreach (var section in sections)
        {
            open = section.Open;
            for (var i = 0; i < section.Statements.Count; i++)
            {
                var statement = section.Statements[i];
                var before = open;
                open = OpenAfter(statement, open);
                if (before.Length > 0)
                {
                    section.Statements[i] = MarkJumps(statement, before, atState, atLabel, semanticModel);
                }
            }

            var nested = Nest(section.Statements, section.Open);
            section.Statements.Clear();
            section.Statements.AddRange(nested);
        }
    }

    // [WHY] A marker inside another statement would be left in the output, as a call of a method that does not exist: a
    // statement that IsFlattened takes for a flattened one stops the lowering instead
    private static void ThrowIfMarkerInside(IReadOnlyList<StateSection> sections)
    {
        foreach (var section in sections)
        {
            foreach (var statement in section.Statements)
            {
                if (statement.GetAnnotatedNodes(s_open)
                    .AsStackEnumerable()
                    .Any(statement, static (node, outer) => node != outer))
                {
                    throw new InvalidOperationException($"Curius: internal error: a {statement.Kind()} around a " +
                                                        "using was not flattened (please report this Curius bug).");
                }
            }
        }
    }

    private static ImmutableArray<ExpressionSyntax> OpenAfter(StatementSyntax statement,
        ImmutableArray<ExpressionSyntax> open)
    {
        if (TryGetOpened(statement, out var resource))
        {
            return open.Add(resource);
        }

        return IsLast(statement) ? open.RemoveAt(open.Length - 1) : open;
    }

    private static bool IsLast(StatementSyntax statement) => statement.HasAnnotation(s_last);

    private static bool TryGetOpened(StatementSyntax statement, [NotNullWhen(true)] out ExpressionSyntax? resource)
    {
        resource = statement.HasAnnotation(s_open) &&
                   statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax marker }
            ? marker.ArgumentList.Arguments[0].Expression
            : null;
        return resource is not null;
    }

    // Writes on each jump to another state, or to a label at the top of one, how many of the open variables stay open
    private static StatementSyntax MarkJumps(StatementSyntax statement, ImmutableArray<ExpressionSyntax> open,
        Dictionary<int, ImmutableArray<ExpressionSyntax>> atState,
        Dictionary<DeclarationKey, (ImmutableArray<ExpressionSyntax> Open, bool StartsState)> atLabel,
        SemanticModel? semanticModel)
    {
        var kept = new Dictionary<SyntaxNode, int>();
        foreach (var node in statement.DescendantNodesAndSelf(static n =>
                     n is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)))
        {
            ImmutableArray<ExpressionSyntax> target;
            var startsState = true;
            switch (node)
            {
                case ReturnStatementSyntax when
                    GetNumber(node, LoweringAnnotations.StateMachineReturnAnnotationKind) is { } state:
                    target = OpenAt(state, atState);
                    break;
                // A goto case of a switch of the user stays in the statement
                case GotoStatementSyntax
                    {
                        RawKind: (int)SyntaxKind.GotoCaseStatement,
                        Expression: LiteralExpressionSyntax { Token.Value: int caseState }
                    } jump when !IsInSwitch(jump, statement):
                    target = OpenAt(caseState, atState);
                    break;
                case GotoStatementSyntax
                    {
                        RawKind: (int)SyntaxKind.GotoStatement, Expression: IdentifierNameSyntax name
                    } when atLabel.TryGetValue(LoweringIdentity.ForReference(name, semanticModel), out var label):
                    (target, startsState) = label;
                    break;
                // The goto to any other label stays in the statement
                case GotoStatementSyntax
                    {
                        RawKind: (int)SyntaxKind.GotoStatement, Expression: IdentifierNameSyntax name
                    } when !HoldsLabel(statement, LoweringIdentity.ForReference(name, semanticModel), semanticModel):
                    throw new InvalidOperationException("Curius: internal error: no state has the label of a goto " +
                                                        "in the scope of a using (please report this Curius bug).");
                default:
                    continue;
            }

            var count = 0;
            while (count < open.Length && count < target.Length && open[count] == target[count])
            {
                count++;
            }

            if (count < target.Length)
            {
                throw new InvalidOperationException("Curius: internal error: a jump would enter the scope of a using " +
                                                    "(please report this Curius bug).");
            }

            // [WHY] A jump inside one state goes through the usings of that state, which dispose what it leaves
            if (count > 0 && startsState)
            {
                kept[node] = count;
            }
        }

        return kept.Count == 0
            ? statement
            : statement.ReplaceNodes(kept.Keys, (original, rewritten) => rewritten.WithAdditionalAnnotations(
                new SyntaxAnnotation(KeptKind, kept[original].ToString(CultureInfo.InvariantCulture))));
    }

    private static bool HoldsLabel(StatementSyntax statement, DeclarationKey label, SemanticModel? semanticModel)
    {
        foreach (var node in statement.DescendantNodesAndSelf())
        {
            if (node is LabeledStatementSyntax labeled &&
                LoweringIdentity.ForDeclaration(labeled, semanticModel).Equals(label))
            {
                return true;
            }
        }

        return false;
    }

    // The state -1 ends the thread
    private static ImmutableArray<ExpressionSyntax> OpenAt(int state,
        Dictionary<int, ImmutableArray<ExpressionSyntax>> atState) =>
        state < 0 ? [] : atState[state];

    private static bool IsInSwitch(SyntaxNode node, StatementSyntax statement)
    {
        for (var ancestor = node; ancestor is not null; ancestor = ancestor == statement ? null : ancestor.Parent)
        {
            if (ancestor is SwitchStatementSyntax)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="jump"/> goes to a state in the scope of the variable that <paramref name="node"/>
    /// disposes, so that it does not dispose it.
    /// </summary>
    public static bool KeepsOpen(StatementSyntax jump, UsingStatementSyntax node) =>
        GetNumber(node, LevelKind) is { } level && KeepsOpen(jump, level);

    /// <summary>
    /// Whether <paramref name="jump"/> keeps the variable open that is number <paramref name="level"/> from outside.
    /// </summary>
    public static bool KeepsOpen(SyntaxNode jump, int level) => GetNumber(jump, KeptKind) is { } kept && level < kept;

    /// <summary>
    /// The number of the variable that <paramref name="node"/> disposes, counted from the outermost one.
    /// </summary>
    public static int GetLevel(UsingStatementSyntax node) =>
        GetNumber(node, LevelKind) ?? throw new InvalidOperationException("A using of an open variable has no level.");

    private static int? GetNumber(SyntaxNode node, string kind)
    {
        foreach (var annotation in node.GetAnnotations(kind))
        {
            if (annotation.Data is { } data)
            {
                return int.Parse(data, CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static ImmutableArray<StatementSyntax> Nest(List<StatementSyntax> statements,
        ImmutableArray<ExpressionSyntax> open)
    {
        var frames = new List<(ExpressionSyntax? Resource, ImmutableArray<StatementSyntax>.Builder Body)>
        {
            (null, ImmutableArray.CreateBuilder<StatementSyntax>())
        };
        Reopen(frames, open);
        foreach (var statement in statements)
        {
            open = OpenAfter(statement, open);
            if (TryGetOpened(statement, out var resource))
            {
                frames.Add((resource, ImmutableArray.CreateBuilder<StatementSyntax>()));
            }
            else if (IsLast(statement))
            {
                Close(frames, s_scope, statement);
            }
            else
            {
                frames[frames.Count - 1].Body.Add(statement);
                if (statement is IfStatementSyntax && Suspends(statement))
                {
                    // [WHY] A thread that suspends has not left the scope: the return must not be in a using that
                    // disposes whenever control leaves it, so the rest of the state opens the scopes again
                    CloseOnFailure(frames);
                    Reopen(frames, open);
                }
            }
        }

        CloseOnFailure(frames);

        return frames[0].Body.ToImmutable();
    }

    private static void Reopen(List<(ExpressionSyntax? Resource, ImmutableArray<StatementSyntax>.Builder Body)> frames,
        ImmutableArray<ExpressionSyntax> open)
    {
        foreach (var resource in open)
        {
            frames.Add((resource, ImmutableArray.CreateBuilder<StatementSyntax>()));
        }
    }

    private static bool Suspends(SyntaxNode node) =>
        node.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(static n => n.HasAnnotations(LoweringAnnotations.StateMachineReturnAnnotationKind));

    private static void CloseOnFailure(
        List<(ExpressionSyntax? Resource, ImmutableArray<StatementSyntax>.Builder Body)> frames)
    {
        while (frames.Count > 1)
        {
            var body = frames[frames.Count - 1].Body;
            if (body
                .AsStackEnumerable()
                .Any(frames.Count - 2, static (statement, level) => !OnlyMovesOn(statement, level)))
            {
                Close(frames, s_failure, null);
                continue;
            }

            // Nothing in it can fail
            frames.RemoveAt(frames.Count - 1);
            frames[frames.Count - 1].Body.AddRange(body);
        }
    }

    // __curius_state = <n>; and a jump that keeps the variable open
    private static bool OnlyMovesOn(StatementSyntax statement, int level) =>
        KeepsOpen(statement, level) || statement is ExpressionStatementSyntax
        {
            Expression: AssignmentExpressionSyntax
            {
                Left: IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.StateMachine.State }
            }
        };

    private static void Close(
        List<(ExpressionSyntax? Resource, ImmutableArray<StatementSyntax>.Builder Body)> frames,
        SyntaxAnnotation kind, SyntaxNode? original)
    {
        var (resource, body) = frames[frames.Count - 1];
        frames.RemoveAt(frames.Count - 1);
        var level = frames.Count - 1;
        var closed = SyntaxFactory.UsingStatement(null, resource, SyntaxFactory.Block(body))
            .WithAdditionalAnnotations(kind,
                new SyntaxAnnotation(LevelKind, level.ToString(CultureInfo.InvariantCulture)));
        frames[frames.Count - 1].Body.Add(original is null ? closed : closed.WithOriginalSpanFrom(original));
    }
}
