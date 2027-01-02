namespace Kassyi.Curius.Compiler.Extensions;

internal static class SyntaxExtensions
{
#pragma warning disable RS1034 // Prefer 'IsKind' for checking syntax kinds (We are implementing IsKind itself)

    // --------------------------------------------------------
    // SyntaxToken IsKind Overloads (Zero Allocation)
    // --------------------------------------------------------

    public static bool IsKind(this SyntaxToken token, SyntaxKind kind1, SyntaxKind kind2)
    {
        var tokenKind = token.Kind();
        return tokenKind == kind1 || tokenKind == kind2;
    }

    public static bool IsKind(this SyntaxToken token, SyntaxKind kind1, SyntaxKind kind2, SyntaxKind kind3)
    {
        var tokenKind = token.Kind();
        return tokenKind == kind1 || tokenKind == kind2 || tokenKind == kind3;
    }

    // --------------------------------------------------------
    // SyntaxNode IsKind Overloads (Zero Allocation)
    // --------------------------------------------------------

    public static bool IsKind(this SyntaxNode node, SyntaxKind kind1, SyntaxKind kind2)
    {
        var nodeKind = node.Kind();
        return nodeKind == kind1 || nodeKind == kind2;
    }

    public static bool IsKind(this SyntaxNode node, SyntaxKind kind1, SyntaxKind kind2, SyntaxKind kind3)
    {
        var nodeKind = node.Kind();
        return nodeKind == kind1 || nodeKind == kind2 || nodeKind == kind3;
    }

#pragma warning restore RS1034

    /// <summary>
    /// Strips outer <see cref="ParenthesizedExpressionSyntax"/> wrappers from <paramref name="expression"/>.
    /// </summary>
    public static ExpressionSyntax UnwrapParentheses(this ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    /// <summary>
    /// Whether <paramref name="assignment"/> names a member of the object that an object initializer or a with
    /// expression makes (<c>new S { X = v }</c>). In any other initializer (<c>stackalloc int[] { x = v }</c>) it is an
    /// assignment.
    /// </summary>
    public static bool IsMemberInitializer(this AssignmentExpressionSyntax assignment) =>
        assignment.Parent is InitializerExpressionSyntax
        {
            RawKind: (int)SyntaxKind.ObjectInitializerExpression or (int)SyntaxKind.WithInitializerExpression
        };

    /// <summary>Whether <paramref name="name"/> is the member that a member initializer assigns.</summary>
    public static bool IsInitializedMemberName(this IdentifierNameSyntax name) =>
        name.Parent is AssignmentExpressionSyntax assignment && assignment.Left == name &&
        assignment.IsMemberInitializer();

    /// <summary>
    /// Strips outer parentheses and null-forgiving operators (<c>x!</c>) from <paramref name="expression"/>, the
    /// wrappers that change neither the value nor the type of what they enclose.
    /// </summary>
    public static ExpressionSyntax UnwrapParenthesesAndNullForgiving(this ExpressionSyntax expression)
    {
        while (true)
        {
            expression = expression.UnwrapParentheses();
            if (expression is not PostfixUnaryExpressionSyntax postfix ||
                !postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression))
            {
                return expression;
            }

            expression = postfix.Operand;
        }
    }

    /// <summary>
    /// Strips every outer wrapper of <paramref name="expression"/> that names what it encloses, its variable or its
    /// value: parentheses, <c>x!</c>, <c>checked(x)</c> and <c>unchecked(x)</c>. Roslyn gives none of them an operation
    /// of its own.
    /// </summary>
    /// <remarks>
    /// <c>checked</c> and <c>unchecked</c> still set the overflow context of an arithmetic operation inside them: a
    /// caller that writes the result as code keeps the wrapper.
    /// </remarks>
    public static ExpressionSyntax UnwrapValueWrappers(this ExpressionSyntax expression)
    {
        while (true)
        {
            expression = expression.UnwrapParenthesesAndNullForgiving();
            if (expression is not CheckedExpressionSyntax checkedExpression)
            {
                return expression;
            }

            expression = checkedExpression.Expression;
        }
    }
}
