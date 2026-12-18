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

    private static TypeArgumentListSyntax CreateTypeArgument(INamedTypeSymbol type) =>
        SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(type.ToCsharpTypeSyntax()));
}
