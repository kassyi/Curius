namespace Kassyi.Curius.Compiler.Transpiler;

// Struct members (#1073): a member of a user struct that holds a construct only the managed path rewrites runs as a copy in
// the holder class of its struct (ManagedMemberRoutes). Two things belong to that: the body of the copy, which reads its
// struct through the reference it takes (SelfType), and the place that runs the member, a using, which
// calls the copy on a variable of its own
internal sealed partial class ManagedExecutionRewriter
{
    /// <summary>
    /// The struct whose member the body is a copy of, for the body of a copy in a holder class: <c>this</c> and the
    /// members read through it become the reference <c>__curius_copy_self</c>. <see langword="null"/> for any other body.
    /// </summary>
    public INamedTypeSymbol? SelfType { get; init; }

    private static IdentifierNameSyntax Self() => SyntaxFactory.IdentifierName(CuriusInternalNames.ManagedCopy.Self);

    public override SyntaxNode? VisitThisExpression(ThisExpressionSyntax node) =>
        SelfType is null ? base.VisitThisExpression(node) : Self().WithTriviaFrom(node);

    // The holder that the copy is written into, which ManagedMemberObstacles asked when it decided that the copy can be
    // written
    private ManagedHolderPlan? _selfPlan;

    private ManagedHolderPlan SelfPlan =>
        _selfPlan ??= ManagedHolderPlan.Of(
            SelfType ?? throw new InvalidOperationException("A body without a struct has no holder."));

    // How the copy writes the use of a member of its struct: the decision that reported the struct as copyable. A use
    // that the decision refuses cannot get here, as the struct would have no copy
    private ManagedSelfMemberUse.FormKind DecideSelfMember(SimpleNameSyntax name, ISymbol symbol)
    {
        var use = ManagedSelfMemberUses.Decide(name, symbol, SelfPlan, semanticModel, semanticModel.Compilation);
        return use.Form == ManagedSelfMemberUse.FormKind.Obstacle
            ? throw new InvalidOperationException(
                $"The managed copy of a member of '{SelfType?.Name}' uses '{symbol.Name}' in a form that it " +
                $"cannot write: {use.Reason}.")
            : use.Form;
    }

    // The name of an instance member of the struct without a qualifier reads it through the implicit this:
    // __curius_copy_self.<name>, or the stub of a member that the holder cannot name
    private SyntaxNode? RewriteImplicitSelf(IdentifierNameSyntax node, SyntaxNode? rewritten)
    {
        if (SelfType is null ||
            rewritten is not SimpleNameSyntax name ||
            semanticModel.GetSymbol(node) is not { } symbol ||
            !ManagedSelfMemberUses.IsMemberOf(symbol, SelfType.OriginalDefinition))
        {
            return rewritten;
        }

        var form = DecideSelfMember(node, symbol);
        if (symbol.IsStatic || !ManagedMemberObstacles.IsImplicitSelfPosition(node))
        {
            return rewritten;
        }

        if (form == ManagedSelfMemberUse.FormKind.Stub)
        {
            return StubSelfMember(symbol, Self(), node);
        }

        return SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            Self(),
            name.WithoutTrivia()
        ).WithTriviaFrom(node);
    }

    // x.<field> or this.<field> of a field that the holder cannot name, through its stub
    private SyntaxNode? TryRewriteSelfMemberAccess(MemberAccessExpressionSyntax node)
    {
        if (SelfType is null ||
            semanticModel.GetSymbol(node) is not { } symbol ||
            !ManagedSelfMemberUses.IsMemberOf(symbol, SelfType.OriginalDefinition) ||
            DecideSelfMember(node.Name, symbol) != ManagedSelfMemberUse.FormKind.Stub)
        {
            return null;
        }

        var receiver = Visit(node.Expression) as ExpressionSyntax ?? node.Expression;
        return StubSelfMember(symbol, receiver.WithoutTrivia(), node);
    }

    // The field, or the auto-property, through the stub of the holder. A field is a variable, so the stub returns it by
    // reference. A property is a value: its getter returns a copy (a call on it, and a pass to an in parameter, work on
    // the copy as in C#). Only what stores into it (an assignment, a compound assignment, an increment) goes to the
    // backing field
    private ExpressionSyntax StubSelfMember(ISymbol symbol, ExpressionSyntax receiver, SyntaxNode node) =>
        symbol switch
        {
            IFieldSymbol field => accessors.SpellField(field, receiver).WithTriviaFrom(node),
            IPropertySymbol property =>
                (PropertyAccessorCall.IsAssignmentTarget(node)
                    ? accessors.SpellBackingField(property, receiver)
                    : accessors.SpellGetter(property, receiver)).WithTriviaFrom(node),
            _ => throw new InvalidOperationException($"'{symbol.Name}' has no stub.")
        };

    // The copy of the Dispose that a using over a value of this type runs, or null when the user's Dispose runs
    private ManagedMemberRoute? GetDisposeRoute(ITypeSymbol? resource) =>
        ManagedMemberAnalysis.FindDispose(resource, semanticModel.Compilation) is { } dispose &&
        ManagedMemberRoutes.Of(dispose, semanticModel.Compilation) is { Form: ManagedRouteForm.StaticDispose } route
            ? route
            : null;

    // using (T x = e) S, using (e) S  ->  { T x = e; try S finally { <holder>.<copy>(ref x); } }
    // A resource declared with several variables is nested, the last one innermost, and disposed in the reverse order
    private SyntaxNode? TryLowerUsingStatement(UsingStatementSyntax original, UsingStatementSyntax visited)
    {
        if (!original.AwaitKeyword.IsKind(SyntaxKind.None))
        {
            return null;
        }

        var resource = original.Declaration is { } declared
            ? semanticModel.GetTypeSymbol(declared.Type)
            : original.Expression is { } expression ? semanticModel.GetTypeSymbol(expression) : null;
        if (GetDisposeRoute(resource) is not { } route)
        {
            return null;
        }

        StatementSyntax body = visited.Statement;
        if (visited.Declaration is { } declaration)
        {
            for (var i = declaration.Variables.Count - 1; i >= 0; i--)
            {
                body = ManagedUsingExpansion.Guard(declaration.Type, declaration.Variables[i], body, route);
            }

            return body.WithTriviaFrom(visited);
        }

        if (visited.Expression is not { } value || resource is null)
        {
            return null;
        }

        // The hidden variable of the C# specification, which holds the value that C# disposes
        var name = CuriusInternalNames.Using.ResourcePrefix + _nextUsingResourceId++;
        var declarator = SyntaxFactory.VariableDeclarator(name)
            .WithInitializer(SyntaxFactory.EqualsValueClause(value.WithoutTrivia()));
        return ManagedUsingExpansion.Guard(resource.ToCsharpTypeSyntax(), declarator, body, route).WithTriviaFrom(visited);
    }

    // { using var x = e; <rest> }  ->  { T x = e; try { <rest> } finally { <holder>.<copy>(ref x); } }
    // C# defines the declaration as the statement over the rest of its block, and the rest is the try
    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var visited = base.VisitBlock(node);
        if (visited is not BlockSyntax block)
        {
            return visited;
        }

        if (block.Statements.Count != node.Statements.Count)
        {
            // [WHY] The statements are paired with the original ones by position. A pass that adds or removes a statement
            // of the block breaks the pairing; leaving a routed using declaration as written would run the user's
            // Dispose, so the transpilation fails instead (CURI0048)
            foreach (var statement in node.Statements)
            {
                if (statement is LocalDeclarationStatementSyntax
                    {
                        UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword,
                        AwaitKeyword.RawKind: (int)SyntaxKind.None
                    } declaration &&
                    GetDisposeRoute(semanticModel.GetTypeSymbol(declaration.Declaration.Type)) is not null)
                {
                    throw new InvalidOperationException(
                        "A block with a using declaration whose Dispose has a managed copy changed its statement count.");
                }
            }

            return visited;
        }

        var statements = block.Statements;
        for (var i = statements.Count - 1; i >= 0; i--)
        {
            if (node.Statements[i] is not LocalDeclarationStatementSyntax
                {
                    UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword,
                    AwaitKeyword.RawKind: (int)SyntaxKind.None
                } original ||
                GetDisposeRoute(semanticModel.GetTypeSymbol(original.Declaration.Type)) is not { } route)
            {
                continue;
            }

            if (statements[i] is not LocalDeclarationStatementSyntax local)
            {
                // [WHY] The count is the same, but a pass changed the kind of the statement; leaving the routed using
                // declaration as it is would run the user's Dispose, so the transpilation fails instead (CURI0048)
                throw new InvalidOperationException(
                    "A using declaration whose Dispose has a managed copy is no longer a local declaration statement.");
            }

            var rest = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count - i - 1);
            for (var k = i + 1; k < statements.Count; k++)
            {
                rest.Add(statements[k]);
            }

            StatementSyntax guarded = SyntaxFactory.Block(rest);
            for (var k = local.Declaration.Variables.Count - 1; k >= 0; k--)
            {
                guarded = ManagedUsingExpansion.Guard(local.Declaration.Type, local.Declaration.Variables[k], guarded, route);
            }

            var kept = ImmutableArray.CreateBuilder<StatementSyntax>(i + 1);
            for (var k = 0; k < i; k++)
            {
                kept.Add(statements[k]);
            }

            kept.Add(guarded.WithLeadingTrivia(local.GetLeadingTrivia()));
            statements = SyntaxFactory.List(kept);
        }

        return block.WithStatements(statements);
    }
}
