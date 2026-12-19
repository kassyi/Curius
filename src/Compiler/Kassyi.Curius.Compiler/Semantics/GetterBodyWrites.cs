namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether the body of a getter that is not declared <c>readonly</c> may assign a field of its struct, so that
/// <c>int Count =&gt; Items.Length</c> counts as the read it is (<see cref="StructMemberWrites"/>).
/// </summary>
/// <remarks>
/// The answer is no only for a body made of the syntax that <see cref="MayAssign(SyntaxNode, INamedTypeSymbol, int)"/>
/// lists, none of which assigns or calls; any other syntax may assign.
/// </remarks>
internal static class GetterBodyWrites
{
    // The getters that a getter reads through one another; a longer chain, or one that returns to itself, may assign
    private const int MaxDepth = 8;

    /// <summary>Whether <paramref name="getter"/> may assign a field of the struct it is read on.</summary>
    public static bool MayAssign(IMethodSymbol getter) => MayAssign(getter, 0);

    private static bool MayAssign(IMethodSymbol getter, int depth)
    {
        // [WHY] Roslyn gives the getter of a constructed type (G<int>) no PartialImplementationPart, only its definition
        var references = (getter.OriginalDefinition.PartialImplementationPart ?? getter).DeclaringSyntaxReferences;
        return depth == MaxDepth || references.Length == 0 ||
            references
                .AsStackEnumerable()
                .Any((getter.ContainingType, depth),
                    static (reference, state) => MayAssign(reference.GetSyntax(), state.ContainingType, state.depth));
    }

    private static bool MayAssign(SyntaxNode node, INamedTypeSymbol type, int depth) => node switch
    {
        // Its code is somewhere else
        AccessorDeclarationSyntax { Body: null, ExpressionBody: null } => true,
        MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } or
            IdentifierNameSyntax => NamesWriter((ExpressionSyntax)node, type, depth),
        // An element of an array field; the indexer of any other type runs code
        ElementAccessExpressionSyntax element =>
            !IsArrayField(element.Expression, type) || AnyChildMayAssign(element.ArgumentList, type, depth),
        AccessorDeclarationSyntax or ArrowExpressionClauseSyntax or BlockSyntax or ReturnStatementSyntax or
            IfStatementSyntax or ElseClauseSyntax or ParenthesizedExpressionSyntax or ConditionalExpressionSyntax or
            BinaryExpressionSyntax or CastExpressionSyntax or ConditionalAccessExpressionSyntax or
            IsPatternExpressionSyntax or ConstantPatternSyntax or RelationalPatternSyntax or UnaryPatternSyntax or
            BinaryPatternSyntax or ArgumentSyntax
            {
                RefKindKeyword.RawKind: (int)SyntaxKind.None
            } => AnyChildMayAssign(node, type, depth),
        PrefixUnaryExpressionSyntax unary => unary.Kind() is not (SyntaxKind.UnaryMinusExpression or
            SyntaxKind.UnaryPlusExpression or SyntaxKind.LogicalNotExpression or SyntaxKind.BitwiseNotExpression) ||
            MayAssign(unary.Operand, type, depth),
        // Items?.Length reads a member of an object or of the value of a Nullable, never of the struct's own storage
        MemberBindingExpressionSyntax => false,
        LiteralExpressionSyntax or ThisExpressionSyntax or PredefinedTypeSyntax or AttributeListSyntax => false,
        _ => true
    };

    private static bool AnyChildMayAssign(SyntaxNode node, INamedTypeSymbol type, int depth)
    {
        foreach (var child in node.ChildNodes())
        {
            if (MayAssign(child, type, depth))
            {
                return true;
            }
        }

        return false;
    }

    // Items.Length, this.Inner.Count, Other: whether the first member of the chain that is no field is one that may
    // assign. What follows it reads a value, unless it returns a reference
    private static bool NamesWriter(ExpressionSyntax expression, INamedTypeSymbol type, int depth)
    {
        if (!TryGetChain(expression, out var chain))
        {
            // A member of an element or of another value that is no field of the struct
            return expression is not MemberAccessExpressionSyntax access || MayAssign(access.Expression, type, depth);
        }

        var fields = StructMemberWrites.LeadingFields(type, chain, out var holder, out var member);
        if (fields == chain.Length || holder.TypeKind == TypeKind.Array)
        {
            return false;
        }

        return member switch
        {
            IPropertySymbol { ReturnsByRef: true } => true,
            IPropertySymbol { GetMethod: { } getter } => !getter.IsReadOnly && MayAssign(getter, depth + 1),
            // A constant or a static member of another type (int.MaxValue) has no way to the struct; what the struct does
            // not declare after this is a member of an extension
            null => fields > 0 || StartsWithThis(expression),
            _ => true
        };
    }

    private static bool StartsWithThis(ExpressionSyntax expression)
    {
        while (expression.UnwrapParentheses() is MemberAccessExpressionSyntax access)
        {
            expression = access.Expression;
        }

        return expression.UnwrapParentheses() is ThisExpressionSyntax;
    }

    private static bool IsArrayField(ExpressionSyntax expression, INamedTypeSymbol type) =>
        TryGetChain(expression, out var chain) &&
        StructMemberWrites.LeadingFields(type, chain, out var holder, out _) == chain.Length &&
        holder.TypeKind == TypeKind.Array;

    // The names of a.b.c, without a leading this
    private static bool TryGetChain(ExpressionSyntax expression, out string[] chain)
    {
        // The names are counted first, then written from the last to the first (the walk meets the outermost first)
        var length = 0;
        var root = expression.UnwrapParentheses();
        while (root is MemberAccessExpressionSyntax
               {
                   RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
               } access)
        {
            length++;
            root = access.Expression.UnwrapParentheses();
        }

        if (root is IdentifierNameSyntax)
        {
            length++;
        }

        chain = length == 0 ? [] : new string[length];
        var index = length;
        expression = expression.UnwrapParentheses();
        while (expression is MemberAccessExpressionSyntax
               {
                   RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
               } access)
        {
            chain[--index] = access.Name.Identifier.ValueText;
            expression = access.Expression.UnwrapParentheses();
        }

        if (expression is IdentifierNameSyntax identifier)
        {
            chain[--index] = identifier.Identifier.ValueText;
        }

        return length > 0 && expression is IdentifierNameSyntax or ThisExpressionSyntax;
    }
}
