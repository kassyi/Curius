namespace Kassyi.Curius.Compiler.Transpiler;

internal sealed partial class ManagedExecutionRewriter
{
    // A use of a member of a generic struct that declares SharedMemory<T> (ManagedTypeKeyedMembers), or a creation or a
    // with that runs one, enters the type-key scope of the closed struct (#543):
    //   <context>.EndTypeKeyScope(<context>.BeginTypeKeyScope<<struct>>(), <use>)
    // The argument is evaluated after the scope begins, so the key of the declaration that the use reaches is salted
    private SyntaxNode? WrapTypeKeyedMemberUse(SyntaxNode? node, SyntaxNode? visited, bool byReference)
    {
        if (node is not ExpressionSyntax use || visited is not ExpressionSyntax rewritten ||
            ManagedTypeKeyedMembers.FindScopeStruct(use, semanticModel) is not { } closedStruct)
        {
            return visited;
        }

        var property = ManagedTypeKeyedMembers.GetUsedProperty(use, semanticModel);
        if (byReference != (property is not null && ManagedTypeKeyedMembers.ReturnsReference(property)))
        {
            return visited;
        }

        var value = SyntaxFactory.Argument(rewritten.WithoutTrivia());
        ExpressionSyntax wrapped = property switch
        {
            { ReturnsByRefReadonly: true } => EndTypeKeyScope("EndReadOnlyReferenceTypeKeyScope", closedStruct,
                value.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword))),
            { ReturnsByRef: true } => EndTypeKeyScope("EndReferenceTypeKeyScope", closedStruct,
                value.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword))),
            { Type: { TypeKind: TypeKind.Pointer or TypeKind.FunctionPointer } pointer } =>
                EndPointerTypeKeyScope(use, pointer, closedStruct, value),
            // A creation spells its type: a target-typed new(...) has no type of its own as an argument, so C# could
            // not infer it (CS0411, #1255)
            null when use is BaseObjectCreationExpressionSyntax or WithExpressionSyntax &&
                      semanticModel.GetTypeSymbol(use) is INamedTypeSymbol created =>
                EndTypeKeyScope(SyntaxFactory.GenericName(SyntaxFactory.Identifier("EndTypeKeyScope"),
                    CreateTypeArgument(created)), closedStruct, value),
            // A collection expression has no type of its own either: the type that it creates is the closed struct
            null when use is CollectionExpressionSyntax =>
                EndTypeKeyScope(SyntaxFactory.GenericName(SyntaxFactory.Identifier("EndTypeKeyScope"),
                    CreateTypeArgument(closedStruct)), closedStruct, value),
            _ => EndTypeKeyScope("EndTypeKeyScope", closedStruct, value)
        };
        return wrapped.WithTriviaFrom(rewritten);
    }

    // A user-defined conversion or an operator true that C# runs on the value of a use enters the type-key scope of its
    // closed struct too (ManagedTypeKeyedMembers.FindOperatorScopes), the conversion and the truth test of the same
    // value from the inside out:
    //   <context>.EndTypeKeyScope<<result>>(<context>.BeginTypeKeyScope<<struct>>(), <use>)
    //   <context>.EndTypeKeyScope<bool>(<context>.BeginTypeKeyScope<<struct>>(), (<use>) ? true : false)
    // C# applies the conversion where the use is passed as the argument, and the operator true to the condition of ?:
    private SyntaxNode? WrapTypeKeyedOperator(SyntaxNode? node, SyntaxNode? visited)
    {
        if (node is not ExpressionSyntax use || visited is not ExpressionSyntax rewritten)
        {
            return visited;
        }

        var scopes = ImmutableArray.CreateBuilder<TypeKeyedOperator>();
        ManagedTypeKeyedMembers.FindOperatorScopes(use, semanticModel, scopes);
        if (scopes.Count == 0)
        {
            return visited;
        }

        var wrapped = rewritten.WithoutTrivia();
        foreach (var scope in scopes)
        {
            wrapped = EndOperator(use, scope, wrapped);
        }

        return wrapped.WithTriviaFrom(visited);
    }

    private ExpressionSyntax EndOperator(ExpressionSyntax use, TypeKeyedOperator scope, ExpressionSyntax value)
    {
        var argument = SyntaxFactory.Argument(value);
        switch (scope.Result)
        {
            case null:
                // (<use>) ? true : false
                var test = SyntaxFactory.ConditionalExpression(SyntaxFactory.ParenthesizedExpression(value),
                    SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression),
                    SyntaxFactory.LiteralExpression(SyntaxKind.FalseLiteralExpression));
                return EndTypeKeyScope(EndTypeKeyScopeOf(SyntaxFactory.PredefinedType(
                    SyntaxFactory.Token(SyntaxKind.BoolKeyword))), scope.Struct, SyntaxFactory.Argument(test));
            // C# takes no pointer as a type argument (CS0306). The parameter is a void*, so a struct that converts to an
            // int* and to a void* would run the other operator there: the cast names the one that C# runs
            case { TypeKind: TypeKind.Pointer or TypeKind.FunctionPointer } pointer:
                return EndPointerTypeKeyScope(use, pointer, scope.Struct, scope.Returned is { } returned
                    ? SyntaxFactory.Argument(SyntaxFactory.CastExpression(returned.ToCsharpTypeSyntax(),
                        SyntaxFactory.ParenthesizedExpression(value)))
                    : argument);
            case { } result:
                return EndTypeKeyScope(EndTypeKeyScopeOf(result.ToCsharpTypeSyntax()), scope.Struct, argument);
        }
    }

    private static GenericNameSyntax EndTypeKeyScopeOf(TypeSyntax type) =>
        SyntaxFactory.GenericName(SyntaxFactory.Identifier("EndTypeKeyScope"),
            SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(type)));

    // (<pointer type>)<context>.EndPointerTypeKeyScope(<begin>, <use>): C# takes no pointer as a type argument
    // (CS0306). A use whose value is dropped is the call alone
    private ExpressionSyntax EndPointerTypeKeyScope(ExpressionSyntax use, ITypeSymbol pointer,
        INamedTypeSymbol closedStruct, ArgumentSyntax value)
    {
        var call = EndTypeKeyScope("EndPointerTypeKeyScope", closedStruct, value);
        return ManagedConditionalAccess.IsValueDropped(use, semanticModel)
            ? call
            : SyntaxFactory.ParenthesizedExpression(SyntaxFactory.CastExpression(pointer.ToCsharpTypeSyntax(), call));
    }

    private static InvocationExpressionSyntax EndTypeKeyScope(string method, INamedTypeSymbol closedStruct,
        ArgumentSyntax value) =>
        EndTypeKeyScope(SyntaxFactory.IdentifierName(method), closedStruct, value);

    // <context>.<method>(<context>.BeginTypeKeyScope<<struct>>(), <value>)
    private static InvocationExpressionSyntax EndTypeKeyScope(SimpleNameSyntax method, INamedTypeSymbol closedStruct,
        ArgumentSyntax value)
    {
        var begin = SyntaxFactory.InvocationExpression(ManagedNames.CreateMemberAccess(
            SyntaxFactory.GenericName(SyntaxFactory.Identifier("BeginTypeKeyScope"),
                CreateTypeArgument(closedStruct))));
        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(method),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList<ArgumentSyntax>(
                [SyntaxFactory.Argument(begin), value])));
    }

    // using (<resource>) <body> of a struct whose Dispose needs the type-key scope of its closed struct
    // (ManagedTypeKeyedMembers.FindDisposeStruct) becomes
    //   using (<context>.EndTypeKeyScopeAfterDispose())
    //   using (<resource>)
    //   using (<context>.BeginTypeKeyScopeBeforeDispose<<struct>>()) <body>
    // C# disposes the inner resource first, so Dispose runs in the scope and the body in the one around the using.
    // Each variable of a declaration gets the two inner usings of its own: the variables before one whose initializer
    // throws are disposed too, and a begin after the last one would not be reached yet
    private StatementSyntax ScopeDispose(UsingStatementSyntax node, UsingStatementSyntax rewritten)
    {
        if (ManagedTypeKeyedMembers.FindDisposeStruct(node, semanticModel, out _) is not { } closedStruct)
        {
            return rewritten;
        }

        var body = rewritten.Statement;
        var disposed = rewritten.WithoutLeadingTrivia();
        if (rewritten.Declaration is { } declaration)
        {
            for (var i = declaration.Variables.Count - 1; i >= 0; i--)
            {
                body = disposed
                    .WithDeclaration(WithVariable(declaration, i))
                    .WithStatement(BeginBeforeDispose(closedStruct, body));
            }
        }
        else
        {
            body = disposed.WithStatement(BeginBeforeDispose(closedStruct, body));
        }

        return SyntaxFactory.UsingStatement(null, EndTypeKeyScopeAfterDispose(), body)
            .WithLeadingTrivia(rewritten.GetLeadingTrivia());
    }

    // using (<context>.BeginTypeKeyScopeBeforeDispose<<struct>>()) <body>
    private static UsingStatementSyntax BeginBeforeDispose(INamedTypeSymbol closedStruct, StatementSyntax body) =>
        SyntaxFactory.UsingStatement(null, BeginTypeKeyScopeBeforeDispose(closedStruct), body);

    private static VariableDeclarationSyntax WithVariable(VariableDeclarationSyntax declaration, int index) =>
        declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(
            declaration.Variables[index].WithoutTrivia()));

    // The same for a using declaration, whose body is the rest of the block: declarations in place of it, the last two
    // for each variable
    //   using <disposal> <e> = <context>.EndTypeKeyScopeAfterDispose();
    //   using <struct> <variable>;
    //   using <disposal> <b> = <context>.BeginTypeKeyScopeBeforeDispose<<struct>>();
    // after the labels of the declaration (VisitBlock)
    private void ScopeDeclaration(ImmutableArray<StatementSyntax>.Builder statements, StatementSyntax declaration,
        INamedTypeSymbol closedStruct)
    {
        statements.Add(DeclareDisposal(EndTypeKeyScopeAfterDispose()));
        var rewritten = Visit(declaration) as LocalDeclarationStatementSyntax ??
                        throw new InvalidOperationException(
                            "The rewrite of a using declaration is no declaration.");
        for (var i = 0; i < rewritten.Declaration.Variables.Count; i++)
        {
            statements.Add(rewritten.WithDeclaration(WithVariable(rewritten.Declaration, i)));
            statements.Add(DeclareDisposal(BeginTypeKeyScopeBeforeDispose(closedStruct)));
        }
    }

    private INamedTypeSymbol? FindDisposeStruct(StatementSyntax statement) =>
        UsingCpuEmitter.TryGetUsingDeclaration(statement, out var declaration)
            ? ManagedTypeKeyedMembers.FindDisposeStruct(declaration, semanticModel, out _)
            : null;

    // new SharedMemory<T>(<n>, <key>) of a member that runs in the type-key scope of its closed struct (the copy of a
    // Dispose or of a property, ManagedMemberCopies) becomes
    //   new SharedMemory<T>(<n>, <context>.SaltSiteKey(<key>))
    // [WHY] The user's own declaration is told apart by its caller info (SharedMemory<T>, IsTypeKeyedSite), which the
    // key in a copy replaces: without the salt, all closed types would share the buffer of the copy
    private ExpressionSyntax SaltTypeKeyedSite(BaseObjectCreationExpressionSyntax node, ExpressionSyntax keyed)
    {
        if (bodyKind != ManagedBodyKind.ManagedVersion ||
            keyed is not BaseObjectCreationExpressionSyntax { ArgumentList: { Arguments.Count: > 1 } list } creation ||
            !semanticModel.TryGetOriginalNode(node, out var original, out var model) ||
            original is not BaseObjectCreationExpressionSyntax source ||
            !Managed.TypeKeyedSharedMemoryCollector.IsTypeKeyed(source, model))
        {
            return keyed;
        }

        var key = list.Arguments[1];
        return creation.WithArgumentList(list.WithArguments(list.Arguments.Replace(key,
            SyntaxFactory.Argument(SyntaxFactory.InvocationExpression(
                ManagedNames.CreateMemberAccess("SaltSiteKey"),
                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(key)))))));
    }

    // using <context>.TypeKeyDisposal __curius_using_resource_<n> = <value>;
    private LocalDeclarationStatementSyntax DeclareDisposal(ExpressionSyntax value) =>
        SyntaxFactory.LocalDeclarationStatement(DeclareVariable(
                SyntaxFactory.ParseTypeName(ManagedNames.Context + ".TypeKeyDisposal"),
                CuriusInternalNames.Using.ResourcePrefix + _nextUsingResourceId++,
                value))
            .WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword));

    private static InvocationExpressionSyntax EndTypeKeyScopeAfterDispose() =>
        SyntaxFactory.InvocationExpression(ManagedNames.CreateMemberAccess("EndTypeKeyScopeAfterDispose"));

    private static InvocationExpressionSyntax BeginTypeKeyScopeBeforeDispose(INamedTypeSymbol closedStruct) =>
        SyntaxFactory.InvocationExpression(ManagedNames.CreateMemberAccess(
            SyntaxFactory.GenericName(SyntaxFactory.Identifier("BeginTypeKeyScopeBeforeDispose"),
                CreateTypeArgument(closedStruct))));

    private static TypeArgumentListSyntax CreateTypeArgument(INamedTypeSymbol type) =>
        SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(type.ToCsharpTypeSyntax()));
}
