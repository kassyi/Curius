namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Removes the calls that C# removes (<see cref="RemovedCalls"/>), their arguments included, from a body that lowering
/// copies, before any pass sees them: no split point, spilled argument or barrier of a removed call is left behind.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] A removed call stands only where a void expression may (<see cref="RemovedCalls"/>), and each place has a form
/// that does nothing:
/// <list type="bullet">
///   <item><description>an expression statement becomes the empty statement <c>;</c></description></item>
///   <item><description>an initializer or incrementor of a <c>for</c> is left out of the list</description></item>
///   <item><description>
///     the expression body of a lambda, a local function, a method or an accessor becomes the empty block <c>{ }</c>
///   </description></item>
///   <item><description>
///     a variable that its arguments declare and later code uses stays declared (<see cref="RemovedCallVariables"/>)
///   </description></item>
/// </list>
/// </para>
/// <para>
/// The nodes it writes carry the original-span annotation of the node they replace (the statement, or the removed call
/// for an empty body), so the passes after it report in the user's source; every other node is kept as it is. The split
/// annotations of the removed call and of the calls in its arguments go with it. The managed rewriter removes the calls
/// of the bodies it copies without lowering with the same helpers.
/// </para>
/// </remarks>
internal sealed class RemovedCallEraser : CSharpSyntaxRewriter
{
    private readonly SemanticModel _semanticModel;

    private RemovedCallEraser(SemanticModel semanticModel) => _semanticModel = semanticModel;

    /// <summary>
    /// <paramref name="body"/> without the calls that C# removes; <paramref name="body"/> itself without a semantic
    /// model, with which nothing is decided.
    /// </summary>
    /// <param name="body">A body annotated with its original spans, or a node of the compilation.</param>
    /// <param name="semanticModel">A model of the compilation.</param>
    public static BlockSyntax Erase(BlockSyntax body, SemanticModel? semanticModel) =>
        semanticModel == null
            ? body
            : new RemovedCallEraser(semanticModel).Visit(body) as BlockSyntax ?? body;

    // A block that never runs (NeverRunCode) becomes the empty block { }
    public override SyntaxNode? Visit(SyntaxNode? node) =>
        node is StatementSyntax && NeverRunCode.IsLeftOut(node, _semanticModel)
            ? SyntaxFactory.Block().WithTriviaFrom(node).WithOriginalSpanFrom(node)
            : base.Visit(node);

    // A call that never runs has no value; default(T) keeps the type of the expression around it
    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node) =>
        NeverRunCode.IsLeftOut(node, _semanticModel) &&
        _semanticModel.GetSymbol(node) is IMethodSymbol
        {
            ReturnsVoid: false,
            DeclaringSyntaxReferences: [var reference]
        } &&
        reference.GetSyntax() is LocalFunctionStatementSyntax { ReturnType: var type }
            ? SyntaxFactory.DefaultExpression(type.WithoutTrivia())
                .WithSpilledTypeSpanFrom(type, _semanticModel.Compilation)
                .WithTriviaFrom(node)
            : base.VisitInvocationExpression(node);

    public override SyntaxNode? VisitExpressionStatement(ExpressionStatementSyntax node) =>
        RemovedCalls.IsRemovedCall(node.Expression, _semanticModel)
            ? ToEmptyStatement(node)
            : base.VisitExpressionStatement(node);

    // The variables that a removed call declares stay declared for the statements after it
    public override SyntaxNode? VisitBlock(BlockSyntax node) =>
        RemovedCallVariables.TryVisit(node.Statements, this, _semanticModel) is { } statements
            ? node.WithStatements(statements)
            : base.VisitBlock(node);

    public override SyntaxNode? VisitSwitchSection(SwitchSectionSyntax node) =>
        RemovedCallVariables.TryVisit(node.Statements, this, _semanticModel) is { } statements
            ? node.WithLabels(VisitList(node.Labels)).WithStatements(statements)
            : base.VisitSwitchSection(node);

    public override SyntaxNode? VisitForStatement(ForStatementSyntax node) =>
        base.VisitForStatement(node) is ForStatementSyntax visited
            ? WithoutRemovedCalls(node, visited, _semanticModel)
            : null;

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) =>
        WithEmptyBodyIfRemoved(node, base.VisitSimpleLambdaExpression(node), _semanticModel);

    public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) =>
        WithEmptyBodyIfRemoved(node, base.VisitParenthesizedLambdaExpression(node), _semanticModel);

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) =>
        WithEmptyBodyIfRemoved(node, base.VisitLocalFunctionStatement(node), _semanticModel);

    /// <summary>
    /// The statement that does nothing in place of <paramref name="statement"/>, a removed call, with its trivia and
    /// its original-span annotation: the empty statement <c>;</c> in a block or a switch section, the empty block
    /// <c>{ }</c> where it is the embedded statement of an <c>if</c>, <c>else</c> or loop (<c>if (c) ;</c> is CS0642).
    /// </summary>
    public static StatementSyntax ToEmptyStatement(ExpressionStatementSyntax statement) =>
        (IsEmbedded(statement) ? (StatementSyntax)SyntaxFactory.Block() : SyntaxFactory.EmptyStatement())
            .WithTriviaFrom(statement)
            .WithOriginalSpanFrom(statement);

    /// <summary>
    /// Whether <paramref name="statement"/> is the embedded statement of an <c>if</c>, <c>else</c>, loop or label
    /// rather than one of the statements of a block or a switch section.
    /// </summary>
    public static bool IsEmbedded(StatementSyntax statement) =>
        statement.Parent is not (BlockSyntax or SwitchSectionSyntax or null);

    /// <summary>
    /// <paramref name="visited"/>, the rewritten <paramref name="original"/>, without the initializers and incrementors
    /// that are removed calls; the elements of both lists correspond one to one. The variables that a removed
    /// initializer leaves to the loop are declared in a block around it: <c>{ int z; for (...) ... }</c>.
    /// </summary>
    public static StatementSyntax WithoutRemovedCalls(ForStatementSyntax original, ForStatementSyntax visited,
        SemanticModel semanticModel)
    {
        var loop = visited
            .WithInitializers(WithoutRemovedCalls(original.Initializers, visited.Initializers, semanticModel))
            .WithIncrementors(WithoutRemovedCalls(original.Incrementors, visited.Incrementors, semanticModel));
        var variables = RemovedCallVariables.FindInInitializers(original, semanticModel);
        return variables.IsEmpty
            ? loop
            : SyntaxFactory.Block(RemovedCallVariables.Declare(variables, original, semanticModel).Add(loop))
                .WithOriginalSpanFrom(original);
    }

    /// <summary>
    /// <paramref name="visited"/>, the rewritten <paramref name="original"/> (a lambda, a local function, a method or
    /// an accessor), with the empty block <c>{ }</c> as its body when its expression body is a removed call;
    /// otherwise <paramref name="visited"/>.
    /// </summary>
    public static SyntaxNode? WithEmptyBodyIfRemoved(SyntaxNode original, SyntaxNode? visited,
        SemanticModel semanticModel)
    {
        switch (original, visited)
        {
            case (AnonymousFunctionExpressionSyntax { ExpressionBody: { } call },
                AnonymousFunctionExpressionSyntax function) when RemovedCalls.IsRemovedCall(call, semanticModel):
                return function
                    .WithExpressionBody(null)
                    .WithBlock(CreateEmptyBody(call));
            case (LocalFunctionStatementSyntax { ExpressionBody.Expression: var call },
                LocalFunctionStatementSyntax function) when RemovedCalls.IsRemovedCall(call, semanticModel):
                return function
                    .WithExpressionBody(null)
                    .WithSemicolonToken(default)
                    .WithBody(CreateEmptyBody(call));
            case (BaseMethodDeclarationSyntax { ExpressionBody.Expression: var call },
                BaseMethodDeclarationSyntax method) when RemovedCalls.IsRemovedCall(call, semanticModel):
                return method
                    .WithExpressionBody(null)
                    .WithSemicolonToken(default)
                    .WithBody(CreateEmptyBody(call));
            case (AccessorDeclarationSyntax { ExpressionBody.Expression: var call },
                AccessorDeclarationSyntax accessor) when RemovedCalls.IsRemovedCall(call, semanticModel):
                return accessor
                    .WithExpressionBody(null)
                    .WithSemicolonToken(default)
                    .WithBody(CreateEmptyBody(call));
            default:
                return visited;
        }
    }

    // { } with the original-span annotation of the removed call it replaces
    private static BlockSyntax CreateEmptyBody(SyntaxNode call) =>
        SyntaxFactory.Block().WithOriginalSpanFrom(call);

    private static SeparatedSyntaxList<ExpressionSyntax> WithoutRemovedCalls(
        SeparatedSyntaxList<ExpressionSyntax> original, SeparatedSyntaxList<ExpressionSyntax> visited,
        SemanticModel semanticModel)
    {
        for (var i = original.Count - 1; i >= 0; i--)
        {
            if (RemovedCalls.IsRemovedCall(original[i], semanticModel))
            {
                visited = visited.RemoveAt(i);
            }
        }

        return visited;
    }
}
