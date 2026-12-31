namespace Kassyi.Curius.Compiler.Transpiler;

// The uses of the member copies (ManagedMemberCopies): a using whose Dispose has a copy, a Sort whose comparison has
// one, and a property that has one.
//
// [WHY] A using variable is readonly, so C# runs a member that is called on one of its fields on a copy of that field,
// and a member that is called on the variable itself in place. The copied body declares it as an ordinary local, because
// the disposer refers to it, and reads a field of it through AsReadOnly, which keeps that difference.
internal sealed partial class ManagedExecutionRewriter
{
    // global::N.S.<disposer> when a using of type runs a copied Dispose
    private bool TryGetDisposer(ITypeSymbol? type, [NotNullWhen(true)] out INamedTypeSymbol? resource,
        [NotNullWhen(true)] out string? disposer)
    {
        resource = type as INamedTypeSymbol;
        disposer = null;
        if (resource is not { TypeKind: TypeKind.Struct } ||
            UsingDisposeLookup.Find(resource, semanticModel.Compilation) is not { } dispose ||
            !ManagedMemberCopies.HasCopy(dispose, semanticModel.Compilation))
        {
            return false;
        }

        disposer = SpellHelper(ManagedMemberCopies.DisposerPrefix, dispose);
        return true;
    }

    // [WHY] dispose.ContainingType is the constructed struct: global::N.G<int>.<helper>
    private static string SpellHelper(string prefix, IMethodSymbol member) =>
        $"{member.ContainingType.GetFullyQualifiedCsharpName()}.{ManagedMemberCopies.GetHelperName(prefix, member)}";

    // The statements that declare the using variable <g> and the disposer <d> of it, in place of the using:
    // <S> <g> = <value>; using <disposer> <d> = new <disposer>(ref <g>);
    // [WHY] <g> is an ordinary local for every struct, a ref struct included: like the using variable, it does not
    // move, so C# takes the address of a field of it and reads a fixed-size buffer of it as a pointer
    // and, when Dispose needs the type-key scope of its closed struct (ManagedTypeKeyedMembers.FindDisposeStruct), the
    // resource that enters it: C# disposes that one first
    // using <disposal> <b> = <context>.BeginTypeKeyScopeBeforeDispose<<S>>();
    // <leading> is the trivia before the resource in the user's code, and the value keeps its own: a #pragma there
    // covers the statement that holds the value
    private void OpenResource(ImmutableArray<StatementSyntax>.Builder statements, INamedTypeSymbol type, string disposer,
        string variable, ExpressionSyntax value, SyntaxTriviaList leading, INamedTypeSymbol? scopeStruct,
        List<(int Start, string Disposer, string Variable)>? opened)
    {
        statements.Add(DeclareResource(type, variable, value, leading));
        if (opened is not null)
        {
            // [WHY] A disposer is a ref struct and does not live across a yield: CloseResource makes it after the scope
            opened.Add((statements.Count, disposer, variable));
        }
        else
        {
            statements.Add(DeclareDisposer(disposer, variable));
        }

        if (scopeStruct is not null)
        {
            statements.Add(DeclareDisposal(BeginTypeKeyScopeBeforeDispose(scopeStruct)));
        }
    }

    // using <disposer> <d> = new <disposer>(ref <g>);
    private LocalDeclarationStatementSyntax DeclareDisposer(string disposer, string variable)
    {
        var name = CuriusInternalNames.Using.ResourcePrefix + _nextUsingResourceId++;
        var disposerType = SyntaxFactory.ParseTypeName(disposer);
        var argument = SyntaxFactory.Argument(SyntaxFactory.IdentifierName(variable))
            .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword));
        return SyntaxFactory.LocalDeclarationStatement(DeclareVariable(
                disposerType,
                name,
                SyntaxFactory.ObjectCreationExpression(disposerType)
                    .WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(argument)))))
            .WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword));
    }

    // using <disposal> <e> = <context>.EndTypeKeyScopeAfterDispose(); before the resources of a using whose Dispose
    // needs a type-key scope, whose closed struct is returned
    private INamedTypeSymbol? OpenDisposeScope(ImmutableArray<StatementSyntax>.Builder statements, SyntaxNode statement)
    {
        var scopeStruct = ManagedTypeKeyedMembers.FindDisposeStruct(statement, semanticModel, out _);
        if (scopeStruct is not null)
        {
            statements.Add(DeclareDisposal(EndTypeKeyScopeAfterDispose()));
        }

        return scopeStruct;
    }

    // <S> <g> = <value>;
    private static LocalDeclarationStatementSyntax DeclareResource(INamedTypeSymbol type, string variable,
        ExpressionSyntax value, SyntaxTriviaList leading) =>
        SyntaxFactory.LocalDeclarationStatement(DeclareVariable(type.ToCsharpTypeSyntax(), variable, value))
            .WithLeadingTrivia(leading);

    // try { <scope> } finally { new <disposer>(ref <g>).Dispose(); }
    private static TryStatementSyntax CloseResource(string disposer, string variable,
        IEnumerable<StatementSyntax> scope)
    {
        var dispose = SyntaxFactory.InvocationExpression(SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            SyntaxFactory.ObjectCreationExpression(SyntaxFactory.ParseTypeName(disposer))
                .WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(variable))
                        .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword))))),
            SyntaxFactory.IdentifierName(nameof(IDisposable.Dispose))));
        return SyntaxFactory.TryStatement(
            SyntaxFactory.Block(scope),
            default,
            SyntaxFactory.FinallyClause(SyntaxFactory.Block(SyntaxFactory.ExpressionStatement(dispose))));
    }

    // <statements> with the statements from <opened> on moved into the try of each resource, the last one innermost
    // Each entry of <opened> is the number of statements up to and with the declaration of the resource
    private static ImmutableArray<StatementSyntax> CloseResources(ImmutableArray<StatementSyntax> statements,
        IReadOnlyList<(int Start, string Disposer, string Variable)> opened)
    {
        for (var i = opened.Count - 1; i >= 0; i--)
        {
            var (start, disposer, variable) = opened[i];
            var closed = CloseResource(disposer, variable, statements.RemoveRange(0, start));
            statements = statements.RemoveRange(start, statements.Length - start).Add(closed);
        }

        return statements;
    }

    private void OpenResources(ImmutableArray<StatementSyntax>.Builder statements,
        VariableDeclarationSyntax declaration, INamedTypeSymbol type, string disposer, SyntaxNode statement,
        List<(int Start, string Disposer, string Variable)> opened)
    {
        var start = statement.FullSpan.Start;
        var yields = ManagedMemberCopies.YieldsInUsing(statement);
        var scopeStruct = OpenDisposeScope(statements, statement);
        foreach (var variable in declaration.Variables)
        {
            var value = Visit(variable.Initializer?.Value) as ExpressionSyntax ??
                        throw new InvalidOperationException(
                            $"The using variable '{variable.Identifier.ValueText}' has no value.");
            OpenResource(statements, type, disposer, variable.Identifier.Text, value,
                GetDirectives(statement, start, value: variable.Initializer?.Value), scopeStruct,
                yields ? opened : null);
            start = variable.FullSpan.End;
        }
    }

    // The directives of the user's statement from <start> to the value, each on a line of its own. The other trivia
    // goes with the tokens that the rewrite drops
    private static SyntaxTriviaList GetDirectives(SyntaxNode statement, int start, SyntaxNode? value)
    {
        if (!statement.ContainsDirectives || value is null)
        {
            return default;
        }

        var directives = SyntaxFactory.TriviaList();
        foreach (var trivia in statement.DescendantTrivia(TextSpan.FromBounds(start, value.FullSpan.Start)))
        {
            if (trivia.IsDirective && trivia.FullSpan.End <= value.FullSpan.Start)
            {
                directives = directives.Add(trivia);
            }
        }

        return directives;
    }

    // <label>: ; <the statements of OpenResource for each variable> in place of a using declaration whose Dispose has a
    // copy, and <label>: ; <the statements of ScopeDeclaration> in place of any other whose Dispose needs a type-key
    // scope; the block of any other statements is visited as it is
    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var hasRewrittenUsing = node.Statements
            .AsStackEnumerable()
            .Any(this, static (statement, self) =>
                self.IsCopiedUsing(statement, out _, out _, out _) || self.FindDisposeStruct(statement) is not null
            );
        if (!hasRewrittenUsing)
        {
            return RemovedCallVariables.TryVisit(node.Statements, this, semanticModel) is { } visitedStatements
                ? node.WithStatements(visitedStatements)
                : base.VisitBlock(node);
        }

        var statements = ImmutableArray.CreateBuilder<StatementSyntax>();
        var opened = new List<(int Start, string Disposer, string Variable)>();
        foreach (var statement in node.Statements)
        {
            var isCopied = IsCopiedUsing(statement, out var declaration, out var type, out var disposer);
            var scopeStruct = isCopied ? null : FindDisposeStruct(statement);
            if (!isCopied && scopeStruct is null)
            {
                if (Visit(statement) is StatementSyntax visited)
                {
                    statements.Add(visited);
                }

                statements.AddRange(RemovedCallVariables.Declare(statement, semanticModel));
                continue;
            }

            var unlabeled = statement;
            for (; unlabeled is LabeledStatementSyntax labeled; unlabeled = labeled.Statement)
            {
                statements.Add(LoweringSyntax.EmptyLabel(labeled.Identifier.Text));
            }

            if (scopeStruct is not null)
            {
                ScopeDeclaration(statements, unlabeled, scopeStruct);
            }
            else if (declaration is not null && type is not null && disposer is not null)
            {
                OpenResources(statements, declaration.Declaration, type, disposer, declaration, opened);
            }
        }

        return node.WithStatements(SyntaxFactory.List(CloseResources(statements.ToImmutable(), opened)));
    }

    private bool IsCopiedUsing(StatementSyntax statement,
        [NotNullWhen(true)] out LocalDeclarationStatementSyntax? declaration,
        [NotNullWhen(true)] out INamedTypeSymbol? type, [NotNullWhen(true)] out string? disposer)
    {
        type = null;
        disposer = null;
        return UsingCpuEmitter.TryGetUsingDeclaration(statement, out declaration) &&
               ManagedMemberCopies.CanOpenUsing(declaration) &&
               TryGetDisposer(semanticModel.GetTypeSymbol(declaration.Declaration.Type), out type, out disposer);
    }

    // using (<S> <g> = <value>) <body> becomes { <the statements of OpenResource> <body> }; using (<value>) <body> the
    // same with a variable of its own, which C# disposes instead of the source of the value
    private BlockSyntax? RewriteCopiedUsing(UsingStatementSyntax node)
    {
        var resource = node.Declaration is { } declaration
            ? semanticModel.GetTypeSymbol(declaration.Type)
            : node.Expression is { } expression ? semanticModel.GetTypeSymbol(expression) : null;
        if (!TryGetDisposer(resource, out var type, out var disposer))
        {
            return null;
        }

        var statements = ImmutableArray.CreateBuilder<StatementSyntax>();
        var opened = new List<(int Start, string Disposer, string Variable)>();
        if (node.Declaration is not null)
        {
            OpenResources(statements, node.Declaration, type, disposer, node, opened);
        }
        else
        {
            var value = Visit(node.Expression) as ExpressionSyntax ??
                        throw new InvalidOperationException("A using statement has no resource.");
            var variable = CuriusInternalNames.Using.ResourcePrefix + _nextUsingResourceId++;
            var scopeStruct = OpenDisposeScope(statements, node);
            OpenResource(statements, type, disposer, variable, value,
                GetDirectives(node, node.FullSpan.Start, node.Expression), scopeStruct,
                ManagedMemberCopies.YieldsInUsing(node) ? opened : null);
        }

        statements.Add(Visit(node.Statement) as StatementSyntax ??
                       throw new InvalidOperationException("A using statement has no body."));
        return SyntaxFactory.Block(SyntaxFactory.List(CloseResources(statements.ToImmutable(), opened)));
    }

    // <disposer>.AsReadOnly(in <g>) for a using variable that the copy declares as an ordinary local, where the name
    // is read through a field or an inline array element of it
    private ExpressionSyntax? TryReadOnlyResource(IdentifierNameSyntax node)
    {
        // [WHY] The syntax around it rules out most names without the semantic model
        if (!ReadsFieldByValue(node) ||
            semanticModel.GetSymbol(node) is not ILocalSymbol { IsUsing: true } local ||
            !TryGetDisposer(local.Type, out _, out var disposer))
        {
            return null;
        }

        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxFactory.ParseTypeName(disposer),
                SyntaxFactory.IdentifierName(ManagedMemberCopyWriter.AsReadOnly)),
            SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.Argument(node.WithoutTrivia())
                    .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword)))));
    }

    // Whether <g> is read through a field or an inline array element of it (<g>.F, (<g>).F, <g>!.F, <g>[i]); a method, a
    // property or an indexer that is called on <g> itself runs in place
    // [WHY] Two forms need a variable that does not move, which a returned reference is not: the address of a field
    // (&<g>.F, CS0212) and a fixed-size buffer read as a pointer (<g>.F.B, CS1666). C# has no others. Both are read from
    // <g> itself, and no copy is lost: neither runs a member that could change the field
    private bool ReadsFieldByValue(ExpressionSyntax variable)
    {
        var readsField = false;
        SyntaxNode node = variable;
        while (true)
        {
            switch (node.Parent)
            {
                case ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                }:
                    break;
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression }:
                    return false;
                case MemberAccessExpressionSyntax access when access.Expression == node &&
                                                              semanticModel.GetSymbol(access) is IFieldSymbol field:
                    if (field.IsFixedSizeBuffer)
                    {
                        return false;
                    }

                    readsField = true;
                    break;
                case ElementAccessExpressionSyntax element when element.Expression == node &&
                                                                semanticModel.GetSymbol(element) is not IPropertySymbol
                                                                {
                                                                    IsIndexer: true
                                                                }:
                    readsField = true;
                    break;
                default:
                    return readsField;
            }

            node = node.Parent;
        }
    }

    // global::System.MemoryExtensions.Sort(<keys>[, <items>]) of a key whose CompareTo has a copy becomes
    // Sort<<key>[, <V>]>(<key>.Wrap(<keys>)[, <items>]); a Sort with a comparer whose Compare has one becomes
    // Sort<<K>[, <V>], <comparer>>(..., new <comparer>(<the user's comparer>))
    // [WHY] The type arguments are written out: the user's list, if any, does not name the new type
    private SyntaxNode? RouteSort(InvocationExpressionSyntax node, SyntaxNode? visited)
    {
        if (ManagedMemberCopies.FindSortMember(node, semanticModel) is not { } member ||
            !ManagedMemberCopies.HasCopy(member, semanticModel.Compilation))
        {
            return visited;
        }

        if (visited is not InvocationExpressionSyntax call ||
            semanticModel.GetSymbol(node) is not IMethodSymbol symbol)
        {
            throw new InvalidOperationException("The rewrite of a Sort call is no call.");
        }

        var method = symbol.GetConstructedReducedFrom() ?? symbol;
        var hasComparer = ManagedMemberCopies.IsComparer(method.Parameters[method.Parameters.Length - 1]);
        var helper = SyntaxFactory.ParseTypeName(SpellHelper(
            hasComparer ? ManagedMemberCopies.ComparerPrefix : ManagedMemberCopies.KeyPrefix, member));
        var replaced = hasComparer ? method.TypeArguments.Length - 1 : 0;
        var typeArguments = SyntaxFactory.SeparatedList<TypeSyntax>();
        for (var i = 0; i < method.TypeArguments.Length; i++)
        {
            typeArguments = typeArguments.Add(i == replaced ? helper : method.TypeArguments[i].ToCsharpTypeSyntax());
        }

        // In the order of the parameters: MemoryExtensionsTranspilerRule refuses named arguments in another one
        var arguments = call.ArgumentList.Arguments;

        return call
            .WithExpression(SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxFactory.ParseTypeName(method.ContainingType.GetFullyQualifiedCsharpName()),
                SyntaxFactory.GenericName(
                    SyntaxFactory.Identifier(method.Name),
                    SyntaxFactory.TypeArgumentList(typeArguments))))
            .WithArgumentList(call.ArgumentList.WithArguments(hasComparer
                ? WrapComparer(arguments, arguments[method.Parameters.Length - 1], helper)
                : WrapKeys(arguments, arguments[0], helper)));
    }

    // new <comparer>(<argument>)
    private static SeparatedSyntaxList<ArgumentSyntax> WrapComparer(SeparatedSyntaxList<ArgumentSyntax> arguments,
        ArgumentSyntax argument, TypeSyntax comparer) =>
        arguments.Replace(argument, argument.WithExpression(SyntaxFactory.ObjectCreationExpression(comparer)
            .WithArgumentList(CreateArgumentList(argument))));

    // <key>.Wrap(<argument>)
    private static SeparatedSyntaxList<ArgumentSyntax> WrapKeys(SeparatedSyntaxList<ArgumentSyntax> arguments,
        ArgumentSyntax argument, TypeSyntax key) =>
        arguments.Replace(argument, argument.WithExpression(SyntaxFactory.InvocationExpression(
            SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, key,
                SyntaxFactory.IdentifierName(ManagedMemberCopyWriter.Wrap)),
            CreateArgumentList(argument))));

    private static ArgumentListSyntax CreateArgumentList(ArgumentSyntax argument) =>
        SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(
            SyntaxFactory.Argument(argument.Expression.WithoutTrivia())));
}
