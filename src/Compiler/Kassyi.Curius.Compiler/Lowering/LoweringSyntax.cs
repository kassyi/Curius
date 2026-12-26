namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The statements that the lowering passes build in many places: jumps, labels and <c>var</c> locals.
/// </summary>
internal static class LoweringSyntax
{
    // goto <label>;
    public static GotoStatementSyntax Goto(string label) =>
        SyntaxFactory.GotoStatement(SyntaxKind.GotoStatement, SyntaxFactory.IdentifierName(label));

    // <label>: ;
    public static LabeledStatementSyntax EmptyLabel(string label) =>
        SyntaxFactory.LabeledStatement(label, SyntaxFactory.EmptyStatement());

    // var <name> = <value>;
    public static LocalDeclarationStatementSyntax DeclareLocal(string name, ExpressionSyntax value) =>
        DeclareLocal(
            SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(name))
                .WithInitializer(SyntaxFactory.EqualsValueClause(value))
        );

    // var <declarator>;
    public static LocalDeclarationStatementSyntax DeclareLocal(VariableDeclaratorSyntax declarator) =>
        SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                SyntaxFactory.IdentifierName("var"),
                SyntaxFactory.SingletonSeparatedList(declarator)
            )
        );

    // var <name> = <value>; with the spilled type span of spilledSource on the declarator, as the passes that hoist
    // split points out of expressions declare their temporaries; NormalizeWhitespace gives it the usual spacing
    public static LocalDeclarationStatementSyntax DeclareTemporary(
        string name,
        ExpressionSyntax value,
        SyntaxNode? spilledSource = null,
        Compilation? compilation = null,
        params SyntaxAnnotation[] declaratorAnnotations)
    {
        var declarator = SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(name))
            .WithInitializer(SyntaxFactory.EqualsValueClause(value))
            .WithAdditionalAnnotations(declaratorAnnotations);
        if (spilledSource != null)
        {
            declarator = declarator.WithSpilledTypeSpanFrom(spilledSource, compilation);
        }

        return DeclareLocal(declarator).NormalizeWhitespace();
    }

    // The declaration of a temporary of type, marked when the frame keeps the ref struct it holds
    public static LocalDeclarationStatementSyntax MarkHeldRefStruct(LocalDeclarationStatementSyntax temporary,
        ITypeSymbol? type)
    {
        var declarator = temporary.Declaration.Variables[0];
        return temporary.ReplaceNode(declarator, FrameHeldRefStructs.Mark(declarator, type));
    }

    // new S(<args>), the creation without its object initializer; 'new S { ... }' gets its empty argument list
    public static BaseObjectCreationExpressionSyntax WithoutInitializer(BaseObjectCreationExpressionSyntax creation) =>
        creation switch
        {
            ObjectCreationExpressionSyntax { ArgumentList: null } named =>
                named.WithType(named.Type.WithoutTrailingTrivia())
                    .WithArgumentList(SyntaxFactory.ArgumentList())
                    .WithInitializer(null),
            _ => creation.WithInitializer(null)
        };

    // <value> with { <members> }, what is left of 'new S(<args>) { <members> }' once value holds the constructed struct
    public static WithExpressionSyntax AssignMembers(ExpressionSyntax value, InitializerExpressionSyntax members,
        BaseObjectCreationExpressionSyntax creation, Compilation? compilation) =>
        SyntaxFactory.WithExpression(
                value.WithTrailingTrivia(SyntaxFactory.Space),
                SyntaxFactory.Token(SyntaxKind.WithKeyword).WithTrailingTrivia(SyntaxFactory.Space),
                SyntaxFactory.InitializerExpression(SyntaxKind.WithInitializerExpression, members.OpenBraceToken,
                    members.Expressions, members.CloseBraceToken))
            .WithSpilledTypeSpanFrom(creation, compilation);

    // ref var <name> = ref <location>;  (ref readonly var for a read-only reference). The declarator carries the
    // spilled type span of origin, as the declarator of a value does, and the annotation that marks a reference
    public static LocalDeclarationStatementSyntax DeclareReference(
        string name,
        ExpressionSyntax location,
        SyntaxNode origin,
        Compilation? compilation,
        bool isReadOnly = false)
    {
        var declarator = SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(name))
            .WithInitializer(SyntaxFactory.EqualsValueClause(SyntaxFactory.RefExpression(location)))
            .WithSpilledTypeSpanFrom(origin, compilation)
            .WithAdditionalAnnotations(new SyntaxAnnotation(LoweringAnnotations.RefTempAnnotationKind));
        var type = SyntaxFactory.RefType(
            SyntaxFactory.Token(SyntaxKind.RefKeyword),
            isReadOnly ? SyntaxFactory.Token(SyntaxKind.ReadOnlyKeyword) : default,
            SyntaxFactory.IdentifierName("var")
        );
        return SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(type, SyntaxFactory.SingletonSeparatedList(declarator))
        ).NormalizeWhitespace();
    }

    // <name>, the use of a reference that DeclareReference declared, with the same span and annotation
    public static IdentifierNameSyntax ReferenceTo(string name, SyntaxNode origin, Compilation? compilation) =>
        SyntaxFactory.IdentifierName(name)
            .WithSpilledTypeSpanFrom(origin, compilation)
            .WithAdditionalAnnotations(new SyntaxAnnotation(LoweringAnnotations.RefTempAnnotationKind));

    // <type> x; for the argument 'out <type> x' of a call that splits, and the reference x that replaces the argument
    // expression; both keep the original span of the designation, which names the local
    public static (LocalDeclarationStatementSyntax Declaration, IdentifierNameSyntax Reference) DeclareOutVariable(
        DeclarationExpressionSyntax declaration, SingleVariableDesignationSyntax designation)
    {
        var annotations = ImmutableArray.CreateRange(
            designation.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind)
        );
        var identifier = designation.Identifier.WithoutTrivia();
        var declarator = SyntaxFactory.VariableDeclarator(identifier).WithAdditionalAnnotations(annotations);
        var statement = SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                declaration.Type.WithoutTrivia(),
                SyntaxFactory.SingletonSeparatedList(declarator)
            )
        ).NormalizeWhitespace();
        var reference = SyntaxFactory.IdentifierName(identifier)
            .WithAdditionalAnnotations(annotations)
            .WithTriviaFrom(declaration);
        return (statement, reference);
    }
}
