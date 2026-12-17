namespace Kassyi.GSharp.Compiler.Transpiler;

// Struct members (#1073): a member of a user struct that holds a construct only the managed path rewrites runs as a copy in
// the holder class of its struct (ManagedMemberRoutes). Two things belong to that: the body of the copy, which reads its
// struct through the reference it takes (SelfType), and the places that run the member, a using and a call of Dispose,
// which call the copy on a variable of their own
internal sealed partial class ManagedExecutionRewriter
{
    /// <summary>
    /// The struct whose member the body is a copy of, for the body of a copy in a holder class: <c>this</c> and the
    /// members read through it become the reference <c>__gsharp_self</c>. <see langword="null"/> for any other body.
    /// </summary>
    public INamedTypeSymbol? SelfType { get; init; }

    private static IdentifierNameSyntax Self() => SyntaxFactory.IdentifierName(GSharpInternalNames.ManagedCopy.Self);

    public override SyntaxNode? VisitThisExpression(ThisExpressionSyntax node) =>
        SelfType is null ? base.VisitThisExpression(node) : Self().WithTriviaFrom(node);

    // The name of an instance member of the struct without a qualifier reads it through the implicit this:
    // __gsharp_self.<name>, or the stub of a member that the holder cannot name
    private SyntaxNode? RewriteImplicitSelf(IdentifierNameSyntax node, SyntaxNode? rewritten)
    {
        if (SelfType is null ||
            rewritten is not SimpleNameSyntax name ||
            !ManagedMemberObstacles.IsImplicitSelfPosition(node) ||
            semanticModel.GetSymbol(node) is not { IsStatic: false } symbol ||
            !IsSelfMember(symbol))
        {
            return rewritten;
        }

        if (TryStubSelfMember(symbol, Self(), node) is { } stub)
        {
            return stub;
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
            !node.IsKind(SyntaxKind.SimpleMemberAccessExpression) ||
            semanticModel.GetSymbol(node) is not { IsStatic: false } symbol ||
            !IsSelfMember(symbol) ||
            accessors.IsAccessible(symbol))
        {
            return null;
        }

        var receiver = Visit(node.Expression) as ExpressionSyntax ?? node.Expression;
        return TryStubSelfMember(symbol, receiver.WithoutTrivia(), node);
    }

    private bool IsSelfMember(ISymbol symbol) =>
        symbol is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary } &&
        SymbolEqualityComparer.Default.Equals(symbol.ContainingType?.OriginalDefinition, SelfType?.OriginalDefinition);

    // The field, or the backing field of the auto-property, through the stub of the holder; null for a member that the
    // holder names
    private ExpressionSyntax? TryStubSelfMember(ISymbol symbol, ExpressionSyntax receiver, SyntaxNode node) =>
        symbol switch
        {
            IFieldSymbol field when !accessors.IsAccessible(field) =>
                accessors.SpellField(field, receiver).WithTriviaFrom(node),
            IPropertySymbol property when !accessors.IsAccessible(property) =>
                accessors.SpellBackingField(property, receiver).WithTriviaFrom(node),
            _ => null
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
                body = Guard(declaration.Type, declaration.Variables[i], body, route);
            }

            return body.WithTriviaFrom(visited);
        }

        if (visited.Expression is not { } value || resource is null)
        {
            return null;
        }

        // The hidden variable of the C# specification, which holds the value that C# disposes
        var name = GSharpInternalNames.Using.ResourcePrefix + _nextUsingResourceId++;
        var declarator = SyntaxFactory.VariableDeclarator(name)
            .WithInitializer(SyntaxFactory.EqualsValueClause(value.WithoutTrivia()));
        return Guard(resource.ToCsharpTypeSyntax(), declarator, body, route).WithTriviaFrom(visited);
    }

    // { using var x = e; <rest> }  ->  { T x = e; try { <rest> } finally { <holder>.<copy>(ref x); } }
    // C# defines the declaration as the statement over the rest of its block, and the rest is the try
    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var visited = base.VisitBlock(node);
        if (visited is not BlockSyntax block || block.Statements.Count != node.Statements.Count)
        {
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
                statements[i] is not LocalDeclarationStatementSyntax local ||
                GetDisposeRoute(semanticModel.GetTypeSymbol(original.Declaration.Type)) is not { } route)
            {
                continue;
            }

            var rest = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count - i - 1);
            for (var k = i + 1; k < statements.Count; k++)
            {
                rest.Add(statements[k]);
            }

            StatementSyntax guarded = SyntaxFactory.Block(rest);
            for (var k = local.Declaration.Variables.Count - 1; k >= 0; k--)
            {
                guarded = Guard(local.Declaration.Type, local.Declaration.Variables[k], guarded, route);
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

    // { <type> <variable>; try <body> finally { <holder>.<copy>(ref <variable>); } }
    private static BlockSyntax Guard(TypeSyntax type, VariableDeclaratorSyntax declarator, StatementSyntax body,
        ManagedMemberRoute route)
    {
        var declaration = SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                type.WithoutTrivia(),
                SyntaxFactory.SingletonSeparatedList(declarator.WithoutTrivia())
            )
        );
        var cleanup = SyntaxFactory.Block(
            SyntaxFactory.ExpressionStatement(
                CallCopy(route, SyntaxFactory.IdentifierName(declarator.Identifier.ValueText))
            )
        );
        return SyntaxFactory.Block(
            declaration,
            SyntaxFactory.TryStatement(
                body as BlockSyntax ?? SyntaxFactory.Block(body),
                default,
                SyntaxFactory.FinallyClause(cleanup)
            )
        );
    }

    // <receiver>.Dispose() on a variable  ->  <holder>.<copy>(ref <receiver>)
    private SyntaxNode? TryRouteDispose(InvocationExpressionSyntax node)
    {
        if (node.ArgumentList.Arguments.Count != 0 ||
            node.Expression is not MemberAccessExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleMemberAccessExpression,
                Name.Identifier.ValueText: nameof(IDisposable.Dispose)
            } access ||
            semanticModel.GetSymbol(node) is not IMethodSymbol method ||
            ManagedMemberKinds.Classify(method.OriginalDefinition) == ManagedMemberKind.None ||
            ManagedMemberRoutes.Of(method, semanticModel.Compilation) is not { Form: ManagedRouteForm.StaticDispose } route ||
            !ManagedMemberObstacles.IsRefReceiver(access.Expression, semanticModel))
        {
            return null;
        }

        var receiver = Visit(access.Expression) as ExpressionSyntax ?? access.Expression;
        return CallCopy(route, receiver.WithoutTrivia()).WithTriviaFrom(node);
    }

    // <holder>.<copy>(ref <target>)
    private static InvocationExpressionSyntax CallCopy(ManagedMemberRoute route, ExpressionSyntax target) =>
        SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression($"{route.HolderName}.{route.GeneratedName}"),
            SyntaxFactory.ArgumentList(
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.Argument(target).WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword))
                )
            )
        );
}
