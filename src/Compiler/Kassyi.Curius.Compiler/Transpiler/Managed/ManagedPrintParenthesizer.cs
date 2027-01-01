namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Adjusts the parentheses of a managed body just before it is printed, so that the text reads as the tree it was
/// printed from: puts the operand of a prefix <c>+</c>, <c>-</c>, <c>++</c> or <c>--</c> in parentheses when it
/// begins with the sign the operator ends in, takes the parentheses off a name that a postfix operator follows, and
/// puts a name right of a <c>&lt;</c> in parentheses when a <c>&gt;</c> follows it that would close type arguments.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] <c>- -q</c> is a negation of a negation, but printed without the space it is the decrement <c>--q</c>, and
/// <c>- --q</c> printed as <c>---q</c> is <c>-- -q</c> (another operand, another value). <c>NormalizeWhitespace</c>
/// separates two tokens only when both are longer than one character and begin alike
/// (<c>SyntaxNormalizer.NeedsSeparator</c> in Roslyn; observed with the Microsoft.CodeAnalysis.CSharp 5.9.0 that
/// Kassyi.Curius.Compiler.csproj references), which leaves <c>- -</c> and <c>+ +</c> together. The generated text
/// is not edited afterwards (BannedSymbols), so the tree carries the separation: <c>-(-q)</c> and <c>-(--q)</c>
/// mean what the source meant. The native path does the same with a space (<c>OperatorSpacing</c>).
/// </para>
/// <para>
/// [WHY] The lowering puts a temporary name where a call was, which leaves <c>(temp)!</c> and
/// <c>(temp) with { ... }</c> in the tree. The C# compiler reads the printed <c>(name)</c> followed by <c>!</c> or
/// an identifier as the start of a cast (<c>LanguageParser.ScanCast</c> and <c>CanFollowCast</c> in Roslyn), so
/// <c>(temp)!</c> is the cast of <c>!x</c> and <c>(temp) with</c> is a cast of a name <c>with</c>. Text the user
/// wrote was read by Roslyn once and has no such parentheses; only a tree that a rewrite built can.
/// </para>
/// <para>
/// [WHY] The table of the parents that take the parentheses off is closed: a postfix operator, a call, an element access and
/// <c>with</c>, where the reader takes <c>(name)</c> for a cast or a name carries no meaning in parentheses. Anywhere else
/// they stay, because the text without them can be the call of a generic method: <c>(a) &lt; b &gt; (c)</c> and
/// <c>a &lt; (b).C, d &gt; (e)</c>, whoever wrote the name. A member access is not in the table: <c>(name).</c> never
/// begins a cast.
/// </para>
/// </remarks>
internal sealed class ManagedPrintParenthesizer : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
    {
        var visited = base.VisitPrefixUnaryExpression(node) as PrefixUnaryExpressionSyntax ?? node;
        // The sign that the operator ends in; the other prefix operators (!, ~, &, *, ^) end in no sign
        var sign = visited.OperatorToken.Kind() switch
        {
            SyntaxKind.PlusToken or SyntaxKind.PlusPlusToken => '+',
            SyntaxKind.MinusToken or SyntaxKind.MinusMinusToken => '-',
            _ => '\0'
        };
        var operand = visited.Operand;
        if (sign == '\0' || operand is ParenthesizedExpressionSyntax || !BeginsWith(operand, sign))
        {
            return visited;
        }

        // <operator>(<operand>)
        return visited.WithOperand(
            SyntaxFactory.ParenthesizedExpression(operand.WithoutTrivia()).WithTriviaFrom(operand)
        );
    }

    public override SyntaxNode? VisitParenthesizedExpression(ParenthesizedExpressionSyntax node)
    {
        var visited = base.VisitParenthesizedExpression(node) as ParenthesizedExpressionSyntax ?? node;
        if (!IsName(visited.Expression) || !IsPostfixReceiver(node))
        {
            return visited;
        }

        // The parentheses go, their trivia stay
        var leading = visited.OpenParenToken.LeadingTrivia
            .AddRange(visited.OpenParenToken.TrailingTrivia)
            .AddRange(visited.Expression.GetLeadingTrivia());
        var trailing = visited.Expression.GetTrailingTrivia()
            .AddRange(visited.CloseParenToken.LeadingTrivia)
            .AddRange(visited.CloseParenToken.TrailingTrivia);
        return visited.Expression.WithLeadingTrivia(leading).WithTrailingTrivia(trailing);
    }

    // [WHY] The lowering puts the name of a temporary where a call was, also in M(a < Wait(), d > (e)): the text
    // M(a < temp, d > (e)) is the call of a generic method a<temp, d>. In parentheses the name is no type argument.
    // Text the user wrote was read as a comparison once, and gets the parentheses only when it looks the same
    public override SyntaxNode? VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        var visited = base.VisitBinaryExpression(node) as BinaryExpressionSyntax ?? node;
        if (!node.IsKind(SyntaxKind.LessThanExpression) || !IsName(visited.Right) ||
            !visited.Left.GetLastToken().IsKind(SyntaxKind.IdentifierToken) || !IsClosedAsTypeArguments(node))
        {
            return visited;
        }

        // <left> < (<name>)
        var right = visited.Right;
        return visited.WithRight(
            SyntaxFactory.ParenthesizedExpression(right.WithoutTrivia()).WithTriviaFrom(right)
        );
    }

    // Whether the name right of the < can end up in the type arguments of a call or of a declaration in a tuple: a > or
    // >> that closes them follows it, at once or in a later element of the same list with only types in between
    private static bool IsClosedAsTypeArguments(BinaryExpressionSyntax lessThan)
    {
        var next = lessThan.Right.GetLastToken().GetNextToken();
        if (!next.IsKind(SyntaxKind.CommaToken))
        {
            return ClosesTypeArguments(next);
        }

        if (next.Parent is not { } list)
        {
            return false;
        }

        foreach (var token in list.DescendantTokens(TextSpan.FromBounds(next.Span.End, list.FullSpan.End)))
        {
            if (ClosesTypeArguments(token))
            {
                return true;
            }

            if (!CanStandInAType(token))
            {
                return false;
            }
        }

        return false;
    }

    private static bool CanStandInAType(SyntaxToken token) => token.Kind() switch
    {
        SyntaxKind.IdentifierToken or SyntaxKind.DotToken or SyntaxKind.ColonColonToken or SyntaxKind.CommaToken or
            SyntaxKind.LessThanToken or SyntaxKind.GreaterThanToken or SyntaxKind.GreaterThanGreaterThanToken or
            SyntaxKind.QuestionToken or SyntaxKind.AsteriskToken or SyntaxKind.OpenBracketToken or
            SyntaxKind.CloseBracketToken => true,
        // (x, y) reads as a tuple type, (c).D does not
        SyntaxKind.OpenParenToken or SyntaxKind.CloseParenToken => token.Parent is TupleExpressionSyntax,
        var kind => SyntaxFacts.IsPredefinedType(kind)
    };

    private static bool ClosesTypeArguments(SyntaxToken token) =>
        token.Parent is BinaryExpressionSyntax comparison &&
        token.Kind() is SyntaxKind.GreaterThanToken or SyntaxKind.GreaterThanGreaterThanToken
            or SyntaxKind.GreaterThanGreaterThanGreaterThanToken &&
        (token.GetNextToken().IsKind(SyntaxKind.OpenParenToken) || IsReadAsADeclaration(comparison));

    // (a < temp, d > e, 1) reads as a tuple whose first element declares e as a variable of type a<temp, d>
    private static bool IsReadAsADeclaration(BinaryExpressionSyntax comparison) =>
        comparison is { Right: IdentifierNameSyntax, Parent: ArgumentSyntax { Parent: TupleExpressionSyntax } };

    private static bool BeginsWith(ExpressionSyntax operand, char sign)
    {
        var text = operand.GetFirstToken().Text;
        return text.Length > 0 && text[0] == sign;
    }

    // The closed table of the parents: the operand of a postfix operator (!, ++, --), the callee of a call, the
    // receiver of an element access, the receiver of with. Any other parent (and a node without one) keeps its
    // parentheses. An argument is wrapped in its Argument node, so it is not a receiver
    private static bool IsPostfixReceiver(ParenthesizedExpressionSyntax node) =>
        node.Parent switch
        {
            PostfixUnaryExpressionSyntax postfix => postfix.Operand == node,
            InvocationExpressionSyntax invocation => invocation.Expression == node,
            ElementAccessExpressionSyntax element => element.Expression == node,
            WithExpressionSyntax with => with.Expression == node,
            _ => false,
        };

    // A name, or names joined with ".": a, a<T>, global::a, a.b.c
    private static bool IsName(ExpressionSyntax expression) =>
        expression switch
        {
            IdentifierNameSyntax or GenericNameSyntax or AliasQualifiedNameSyntax => true,
            MemberAccessExpressionSyntax member => member.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                IsName(member.Expression) &&
                member.Name is IdentifierNameSyntax or GenericNameSyntax,
            _ => false,
        };
}
