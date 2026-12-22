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
    // and for a ref struct, which the disposer holds itself:
    // using <disposer> <d> = new <disposer>(<value>); ref <S> <g> = ref <d>.GetValue();
    private void OpenResource(ImmutableArray<StatementSyntax>.Builder statements, INamedTypeSymbol type, string disposer,
        string variable, ExpressionSyntax value)
    {
        var name = CuriusInternalNames.Using.ResourcePrefix + _nextUsingResourceId++;
        var disposerType = SyntaxFactory.ParseTypeName(disposer);
        var argument = type.IsRefLikeType
            ? SyntaxFactory.Argument(value.WithoutTrivia())
            : SyntaxFactory.Argument(SyntaxFactory.IdentifierName(variable))
                .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword));
        var open = SyntaxFactory.LocalDeclarationStatement(DeclareVariable(
                disposerType,
                name,
                SyntaxFactory.ObjectCreationExpression(disposerType)
                    .WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(argument)))))
            .WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword));
        if (!type.IsRefLikeType)
        {
            statements.Add(SyntaxFactory.LocalDeclarationStatement(
                DeclareVariable(type.ToCsharpTypeSyntax(), variable, value.WithoutTrivia())));
            statements.Add(open);
            return;
        }

        statements.Add(open);
        var resource = SyntaxFactory.InvocationExpression(SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            SyntaxFactory.IdentifierName(name),
            SyntaxFactory.IdentifierName(ManagedMemberCopyWriter.GetValue)));
        statements.Add(SyntaxFactory.LocalDeclarationStatement(DeclareVariable(
            SyntaxFactory.RefType(type.ToCsharpTypeSyntax()), variable, SyntaxFactory.RefExpression(resource))));
    }

    private void OpenResources(ImmutableArray<StatementSyntax>.Builder statements,
        VariableDeclarationSyntax declaration, INamedTypeSymbol type, string disposer)
    {
        foreach (var variable in declaration.Variables)
        {
            var value = Visit(variable.Initializer?.Value) as ExpressionSyntax ??
                        throw new InvalidOperationException(
                            $"The using variable '{variable.Identifier.ValueText}' has no value.");
            OpenResource(statements, type, disposer, variable.Identifier.Text, value);
        }
    }

    // <label>: ; <the statements of OpenResource for each variable> in place of a using declaration whose Dispose has a
    // copy; the block of any other statements is visited as it is
    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var hasCopiedUsing = node.Statements
            .AsStackEnumerable()
            .Any(this, static (statement, self) => self.IsCopiedUsing(statement, out _, out _, out _));
        if (!hasCopiedUsing)
        {
            return base.VisitBlock(node);
        }

        var statements = ImmutableArray.CreateBuilder<StatementSyntax>();
        foreach (var statement in node.Statements)
        {
            if (!IsCopiedUsing(statement, out var variables, out var type, out var disposer))
            {
                if (Visit(statement) is StatementSyntax visited)
                {
                    statements.Add(visited);
                }

                continue;
            }

            for (var current = statement; current is LabeledStatementSyntax labeled; current = labeled.Statement)
            {
                statements.Add(LoweringSyntax.EmptyLabel(labeled.Identifier.Text));
            }

            OpenResources(statements, variables, type, disposer);
        }

        return node.WithStatements(SyntaxFactory.List(statements.ToImmutable()));
    }

    private bool IsCopiedUsing(StatementSyntax statement, [NotNullWhen(true)] out VariableDeclarationSyntax? variables,
        [NotNullWhen(true)] out INamedTypeSymbol? type, [NotNullWhen(true)] out string? disposer)
    {
        variables = null;
        type = null;
        disposer = null;
        if (!UsingCpuEmitter.TryGetUsingDeclaration(statement, out var declaration) ||
            !TryGetDisposer(semanticModel.GetTypeSymbol(declaration.Declaration.Type), out type, out disposer))
        {
            return false;
        }

        variables = declaration.Declaration;
        return true;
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
        if (node.Declaration is not null)
        {
            OpenResources(statements, node.Declaration, type, disposer);
        }
        else
        {
            var value = Visit(node.Expression) as ExpressionSyntax ??
                        throw new InvalidOperationException("A using statement has no resource.");
            OpenResource(statements, type, disposer, CuriusInternalNames.Using.ResourcePrefix + _nextUsingResourceId++,
                value);
        }

        statements.Add(Visit(node.Statement) as StatementSyntax ??
                       throw new InvalidOperationException("A using statement has no body."));
        return SyntaxFactory.Block(SyntaxFactory.List(statements.ToImmutable()));
    }

    // <disposer>.AsReadOnly(in <g>) for a using variable that the copy declares as an ordinary local, where the name
    // is read through a field or an inline array element of it
    private ExpressionSyntax? TryReadOnlyResource(IdentifierNameSyntax node)
    {
        if (semanticModel.GetSymbol(node) is not ILocalSymbol { IsUsing: true } local ||
            !ReadsFieldOf(node) ||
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

    // <g>.F, (<g>).F, <g>!.F and <g>[i] of an inline array; a method, a property or an indexer runs on <g> itself
    private bool ReadsFieldOf(ExpressionSyntax variable)
    {
        SyntaxNode node = variable;
        while (node.Parent is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax
               {
                   RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
               })
        {
            node = node.Parent;
        }

        return node.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Expression == node =>
                semanticModel.GetSymbol(access) is IFieldSymbol,
            ElementAccessExpressionSyntax element when element.Expression == node =>
                semanticModel.GetSymbol(element) is not IPropertySymbol { IsIndexer: true },
            _ => false
        };
    }

    // global::System.MemoryExtensions.Sort(<keys>[, <items>]) of a key whose CompareTo has a copy becomes
    // Sort<<K>[, <V>], <comparer>>(<keys>[, <items>], comparer: default(<comparer>)); a Sort with a comparer whose
    // Compare has one becomes Sort<...>(..., new <comparer>(<the user's comparer>))
    // [WHY] The type arguments are written out: the user's list, if any, does not name the new comparer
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
        var comparer = SyntaxFactory.ParseTypeName(SpellHelper(ManagedMemberCopies.ComparerPrefix, member));
        var typeArguments = SyntaxFactory.SeparatedList<TypeSyntax>();
        var userTypeCount = method.TypeArguments.Length - (hasComparer ? 1 : 0);
        for (var i = 0; i < userTypeCount; i++)
        {
            typeArguments = typeArguments.Add(method.TypeArguments[i].ToCsharpTypeSyntax());
        }

        return call
            .WithExpression(SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxFactory.ParseTypeName(method.ContainingType.GetFullyQualifiedCsharpName()),
                SyntaxFactory.GenericName(
                    SyntaxFactory.Identifier(method.Name),
                    SyntaxFactory.TypeArgumentList(typeArguments.Add(comparer)))))
            .WithArgumentList(call.ArgumentList.WithArguments(hasComparer
                ? WrapComparer(call.ArgumentList.Arguments, comparer)
                : call.ArgumentList.Arguments.Add(CreateDefaultComparer(comparer))));
    }

    // comparer: default(<comparer>)
    private static ArgumentSyntax CreateDefaultComparer(TypeSyntax comparer) =>
        SyntaxFactory.Argument(SyntaxFactory.DefaultExpression(comparer))
            .WithNameColon(SyntaxFactory.NameColon(ComparerParameter));

    // new <comparer>(<argument>) in the argument named comparer, or in the last one
    private static SeparatedSyntaxList<ArgumentSyntax> WrapComparer(SeparatedSyntaxList<ArgumentSyntax> arguments,
        TypeSyntax comparer)
    {
        var index = arguments.Count - 1;
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i].NameColon?.Name.Identifier.ValueText == ComparerParameter)
            {
                index = i;
            }
        }

        var argument = arguments[index];
        var wrapped = SyntaxFactory.ObjectCreationExpression(comparer)
            .WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.Argument(argument.Expression.WithoutTrivia()))));
        return arguments.Replace(argument, argument.WithExpression(wrapped));
    }

    private const string ComparerParameter = "comparer";
}
