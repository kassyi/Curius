namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the overflow context of the source again around the operators that the state machine took out of their
/// <c>checked { }</c> or <c>unchecked { }</c> block.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="BranchRewriter"/> flattens a block that holds a split point. The C++ paths read the context of each operator
/// from the source (<see cref="OverflowContext"/>); the managed path prints C#, where the context is what is written
/// around the operator.
/// </para>
/// <para>
/// Only the outermost operator whose context differs from the one it stands in is wrapped, as in
/// <c>a[checked(i + 1)] = b;</c>: it is always a value, so the assigned variables, <c>ref</c> arguments and declarations
/// around it stay as they are. An operator that is a statement (<c>x += y;</c>, <c>i++;</c>) gets a block instead.
/// </para>
/// </remarks>
internal sealed class ManagedOverflowContexts : CSharpSyntaxRewriter
{
    private readonly SemanticModel _semanticModel;

    // The context that the text written so far gives to the visited node
    private bool _isChecked;

    // Whether a checked or unchecked of that text sets it, not the option of the compilation
    private bool _isWritten;

    private ManagedOverflowContexts(SemanticModel semanticModel)
    {
        _semanticModel = semanticModel;
        _isChecked = OverflowContext.IsCheckedByDefault(semanticModel.Compilation);
    }

    /// <summary>
    /// <paramref name="loweredBody"/>, a state machine body whose lowering flattened such a block
    /// (<see cref="LoweredStateMachine.FlattensOverflowContext"/>), with the context of each operator as the source sets it.
    /// </summary>
    public static BlockSyntax Restore(BlockSyntax loweredBody, SemanticModel semanticModel) =>
        new ManagedOverflowContexts(semanticModel).Visit(loweredBody) as BlockSyntax
        ?? throw new InvalidOperationException("Restoring the overflow contexts removed the body.");

    public override SyntaxNode? Visit(SyntaxNode? node) =>
        node is ExpressionSyntax expression && NeedsContext(expression, out var isChecked)
            ? SyntaxFactory.CheckedExpression(
                    isChecked ? SyntaxKind.CheckedExpression : SyntaxKind.UncheckedExpression,
                    (ExpressionSyntax)VisitIn(isChecked, expression.WithoutTrivia()))
                .WithTriviaFrom(expression)
            : base.Visit(node);

    public override SyntaxNode VisitCheckedExpression(CheckedExpressionSyntax node) =>
        node.WithExpression(
            (ExpressionSyntax)VisitIn(node.IsKind(SyntaxKind.CheckedExpression), node.Expression));

    public override SyntaxNode VisitCheckedStatement(CheckedStatementSyntax node) =>
        node.WithBlock((BlockSyntax)VisitIn(node.IsKind(SyntaxKind.CheckedStatement), node.Block));

    // x += y; -> checked { x += y; }
    // x += F(out var z); -> if (checked(x += F(out var z)) is var _) { }, which keeps z in the scope of the statements
    // that follow. [WHY] Not _ = checked(...): it assigns a local that the user named _
    // if (c) x += F(out var z); else y; -> if (c) checked { x += F(out var z); } else y; as an else would belong to the
    // written if, and C# ends the scope of z with the statement
    public override SyntaxNode? VisitExpressionStatement(ExpressionStatementSyntax node)
    {
        if (!NeedsContext(node.Expression, out var isChecked))
        {
            return base.VisitExpressionStatement(node);
        }

        if (!DeclaresVariable(node.Expression) || !IsInStatementList(node))
        {
            return WrapStatement(node, isChecked);
        }

        // Visiting the expression wraps it
        var wrapped = (ExpressionSyntax)(Visit(node.Expression.WithoutTrivia()) ?? node.Expression);
        var discard = SyntaxFactory.VarPattern(SyntaxFactory.DiscardDesignation());
        return SyntaxFactory.IfStatement(SyntaxFactory.IsPatternExpression(wrapped, discard), SyntaxFactory.Block())
            .NormalizeWhitespace();
    }

    // The initializers and incrementors of a for loop are statements that cannot be a checked expression
    public override SyntaxNode? VisitForStatement(ForStatementSyntax node) =>
        FindStatementContext(node.Initializers) is { } initializerContext
            ? WrapStatement(node, initializerContext)
            : FindStatementContext(node.Incrementors) is { } incrementorContext
                ? WrapStatement(node, incrementorContext)
                : base.VisitForStatement(node);

    // The element conversion of the loop has no operator of its own
    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node) =>
        IsMovedOut(node, out var isChecked)
            ? WrapStatement(node, isChecked)
            : base.VisitForEachStatement(node);

    // void F() => x++; -> void F() { checked { x++; } }
    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) =>
        node.ExpressionBody is { Expression: var body } &&
        node.ReturnType is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } &&
        NeedsContext(body, out var isChecked)
            ? node.WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(SyntaxFactory.Block(ToStatement(body, isChecked)))
            : base.VisitLocalFunctionStatement(node);

    public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) =>
        IsStatementLambda(node, out var body, out var isChecked)
            ? node.WithExpressionBody(null).WithBlock(SyntaxFactory.Block(ToStatement(body, isChecked)))
            : base.VisitParenthesizedLambdaExpression(node);

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) =>
        IsStatementLambda(node, out var body, out var isChecked)
            ? node.WithExpressionBody(null).WithBlock(SyntaxFactory.Block(ToStatement(body, isChecked)))
            : base.VisitSimpleLambdaExpression(node);

    // Whether the body of lambda is an operator that is a statement: the lambda returns nothing
    private bool IsStatementLambda(LambdaExpressionSyntax lambda, [NotNullWhen(true)] out ExpressionSyntax? body,
        out bool isChecked)
    {
        body = lambda.ExpressionBody;
        isChecked = false;
        return body is not null &&
               NeedsContext(body, out isChecked) &&
               _semanticModel.GetSymbol(lambda) is IMethodSymbol { ReturnsVoid: true };
    }

    private StatementSyntax ToStatement(ExpressionSyntax expression, bool isChecked) =>
        WrapStatement(SyntaxFactory.ExpressionStatement(expression.WithoutTrivia()), isChecked);

    private CheckedStatementSyntax WrapStatement(StatementSyntax statement, bool isChecked) =>
        SyntaxFactory.CheckedStatement(
                isChecked ? SyntaxKind.CheckedStatement : SyntaxKind.UncheckedStatement,
                SyntaxFactory.Block((StatementSyntax)VisitIn(isChecked, statement.WithoutTrivia())))
            .WithTriviaFrom(statement);

    private SyntaxNode VisitIn(bool isChecked, SyntaxNode node)
    {
        var outer = (_isChecked, _isWritten);
        (_isChecked, _isWritten) = (isChecked, true);
        var visited = Visit(node) ?? node;
        (_isChecked, _isWritten) = outer;
        return visited;
    }

    private bool? FindStatementContext(SeparatedSyntaxList<ExpressionSyntax> expressions)
    {
        foreach (var expression in expressions)
        {
            if (NeedsContext(expression, out var isChecked))
            {
                return isChecked;
            }
        }

        return null;
    }

    private bool NeedsContext(ExpressionSyntax expression, out bool isChecked)
    {
        isChecked = _isChecked;
        return ReadsContext(expression) && IsMovedOut(expression, out isChecked);
    }

    // Whether the source gives node another context than the text around it does. A node that the lowering made up has
    // no context; the nodes of the source inside it are visited on their own
    private bool IsMovedOut(SyntaxNode node, out bool isChecked)
    {
        isChecked = _isChecked;
        if (_semanticModel.GetOriginalNode(node) is not { } original)
        {
            return false;
        }

        isChecked = OverflowContext.IsChecked(original, _semanticModel.Compilation);
        return isChecked != _isChecked ||
               (!isChecked && !_isWritten && IsUncheckedConstant(node, original));
    }

    // [WHY] C# rejects a constant that overflows wherever no unchecked is written around it (CS0220), also when the
    // option of the compilation leaves the other operators unchecked
    private bool IsUncheckedConstant(SyntaxNode node, SyntaxNode original) =>
        _semanticModel.GetSafeConstantValue(node).HasValue &&
        original.Ancestors()
            .AsStackEnumerable()
            .Any(static ancestor => ancestor.IsKind(SyntaxKind.UncheckedStatement) ||
                                    ancestor.IsKind(SyntaxKind.UncheckedExpression));

    // The operators whose result depends on the context (C# spec §12.8.20), a user-defined one with a checked form
    // included
    private static bool ReadsContext(ExpressionSyntax expression) => expression.Kind() switch
    {
        SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or SyntaxKind.MultiplyExpression or
            SyntaxKind.DivideExpression or SyntaxKind.UnaryMinusExpression or SyntaxKind.CastExpression or
            SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression or
            SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression => true,
        // a?.X += y is one statement: the assignment cannot be wrapped alone
        SyntaxKind.ConditionalAccessExpression =>
            ((ConditionalAccessExpressionSyntax)expression).WhenNotNull is AssignmentExpressionSyntax whenNotNull &&
            ReadsContext(whenNotNull),
        // Every compound assignment: x |= y converts its result to the type of x as well
        _ => expression is AssignmentExpressionSyntax and not
            { RawKind: (int)SyntaxKind.SimpleAssignmentExpression or (int)SyntaxKind.CoalesceAssignmentExpression }
    };

    // Whether statement, under its labels, stands in a block or a switch section, where the statements after it see the
    // variables it declares
    private static bool IsInStatementList(StatementSyntax statement)
    {
        var parent = statement.Parent;
        while (parent is LabeledStatementSyntax)
        {
            parent = parent.Parent;
        }

        return parent is BlockSyntax or SwitchSectionSyntax;
    }

    private static bool DeclaresVariable(ExpressionSyntax expression) =>
        expression.DescendantNodes()
            .AsStackEnumerable()
            .Any(static node => node is SingleVariableDesignationSyntax);
}
