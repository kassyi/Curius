using Kassyi.Curius.Compiler.Ir.Splitting;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Turns a short-circuit operator (<c>&amp;&amp;</c>, <c>||</c>) or a conditional operator (<c>?:</c>) whose
/// conditionally evaluated operand holds a warp primitive or a call that may suspend into an <c>if</c> statement.
/// </summary>
/// <remarks>
/// <see cref="WarpInstructionRewriter"/> hoists such calls in front of their statement, where they would run
/// unconditionally. After this pass the call sits in a branch that <see cref="BranchRewriter"/> lowers like any other.
/// <code>
/// bool ok = a &amp;&amp; S();   →   var t = a; if (t) { t = S(); } bool ok = t;
/// T c = a &amp;&amp; S();     →   var l = default; l = a; var r = default; if (__curius_truth_test(l)) { r = l; } else { r = l &amp; S(); } T c = r;
/// int v = c ? S() : x;   →   var t = default; if (c) { t = S(); } else { t = x; } int v = t;
/// </code>
/// The temporary of a conditional operator or a user-defined short-circuit operator is initialized with <c>default</c>
/// carrying the span of the original operator, which is how <see cref="Transpiler.HoistedFieldTypeResolver"/> finds its
/// type.
/// </remarks>
/// <param name="names">
/// The names of the temporaries of the method, shared with the other passes that declare temporaries; a new set when
/// omitted.
/// </param>
/// <param name="semanticModel">
/// A semantic model of the body, used to recognize user-defined <c>&amp;&amp;</c> / <c>||</c> operators and to bind
/// what C# evaluates before a split of an assignment (<see cref="SplitAssignmentBinder"/>). Without it, nothing is
/// bound.
/// </param>
public class ConditionalEvaluationRewriter(LoweringTempNames? names = null, SemanticModel? semanticModel = null)
    : CSharpSyntaxRewriter, IBlockLoweringPass
{
    private readonly LoweringTempNames _names = names ?? new LoweringTempNames();
    private readonly SemanticModel? _semanticModel = semanticModel;
    private SplitAssignmentBinder? _binder;

    /// <summary>
    /// Where the temporaries of the method live. A reference that an assignment target selects is bound to a local only
    /// on the stack models: the frame of a state machine cannot hold it across a split.
    /// </summary>
    internal IrSpillForm Form { get; init; } = IrSpillForm.Frame;

    // Made on the first use, when Form is set
    private SplitAssignmentBinder? Binder =>
        _semanticModel == null ? null : _binder ??= new SplitAssignmentBinder(_names, _semanticModel, Form);

    /// <summary>Rewrites the conditional operators in the block that need it.</summary>
    public BlockSyntax Rewrite(BlockSyntax block) =>
        Visit(block) as BlockSyntax ??
        throw new InvalidOperationException("Conditional evaluation lowering removed the block.");

    public override SyntaxNode VisitBlock(BlockSyntax node) => node.WithStatements(RewriteStatements(node.Statements));

    public override SyntaxNode VisitSwitchSection(SwitchSectionSyntax node)
    {
        // [WHY] The temporaries stay directly in the section, which the C++ braces (TranspileSwitchSection). A block
        // around them would end the C# scope of the section's locals, which another section may use (#795).
        return node.WithStatements(RewriteStatements(node.Statements));
    }

    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        // An embedded statement without braces ('if (c) x = a && S();', 'if (c) (a[i], x) = S();') has no list for the
        // temporaries
        if (node is StatementSyntax statement and not BlockSyntax &&
            statement.Parent is not (BlockSyntax or SwitchSectionSyntax or LabeledStatementSyntax))
        {
            var rewritten = ImmutableArray.CreateBuilder<StatementSyntax>();
            RewriteStatement(statement, rewritten);
            return rewritten.Count == 1 ? rewritten[0] : SyntaxFactory.Block(rewritten);
        }

        return base.Visit(node);
    }

    // Lambdas and local functions are not part of the state machine (CURI0062)
    public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => node;

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => node;

    public override SyntaxNode? VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => node;

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) => node;

    private SyntaxList<StatementSyntax> RewriteStatements(SyntaxList<StatementSyntax> statements)
    {
        var rewritten = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count);
        foreach (var statement in statements)
        {
            RewriteStatement(statement, rewritten);
        }

        return SyntaxFactory.List(rewritten);
    }

    private void RewriteStatement(StatementSyntax original, ImmutableArray<StatementSyntax>.Builder rewritten)
    {
        var pending = new Stack<StatementSyntax>();
        pending.Push(original);

        // A rewritten statement goes back on the stack: its operands may hold further conditional operators. One whose
        // targets and elements are bound gives no further temporaries, so it is not bound twice
        while (pending.Count > 0)
        {
            var statement = pending.Pop();
            // [WHY] A statement the split pass of the IR wrote out has no conditional left that holds a split
            if (statement.HasAnnotations(LoweringAnnotations.IrLoweredAnnotationKind))
            {
                rewritten.Add(statement);
                continue;
            }

            var conditional = FindConditional(statement);
            if (Binder is { } binder && binder.TryBind(statement, conditional, out var bound))
            {
                PushAll(pending, bound);
                continue;
            }

            if (conditional == null)
            {
                // Not Visit, which would take a statement without a parent for an embedded one
                rewritten.Add(base.Visit(statement) as StatementSyntax
                              ?? throw new InvalidOperationException(
                                  "Conditional evaluation lowering removed a statement."));
                continue;
            }

            // var <result> = c ? x : S();  is the temporary of the operator already (SplitAssignmentBinder)
            var declared = FindDeclaredResult(statement, conditional);
            var (prefix, temp) = conditional is BinaryExpressionSyntax logical && IsUserDefined(logical)
                ? LowerUserDefined(logical, declared)
                : Lower(conditional, declared);
            if (declared == null)
            {
                pending.Push(statement.ReplaceNode(conditional, temp.WithTriviaFrom(conditional)));
            }

            PushAll(pending, prefix);
        }
    }

    // Pushes the statements so that the first one is popped first
    private static void PushAll(Stack<StatementSyntax> pending, ImmutableArray<StatementSyntax> statements)
    {
        for (var i = statements.Length - 1; i >= 0; i--)
        {
            pending.Push(statements[i]);
        }
    }

    // The name that statement declares for the value of conditional alone, or null
    private static string? FindDeclaredResult(StatementSyntax statement, ExpressionSyntax conditional) =>
        statement is LocalDeclarationStatementSyntax
        {
            Declaration.Variables: [{ Identifier.ValueText: var name, Initializer.Value: var value }]
        } && LoweringTempNames.IsConditionTemp(name) && value.UnwrapParentheses() == conditional
            ? name
            : null;

    private bool IsUserDefined(BinaryExpressionSyntax binary) =>
        _semanticModel != null && OperatorMacroSyntax.IsUserDefinedShortCircuit(binary, _semanticModel);

    // var <left> = default; <left> = <x>; var <result> = default;
    // if (__curius_truth_test(<left>)) { <result> = <left>; } else { <result> = <left> & <y>; }
    private (ImmutableArray<StatementSyntax> Prefix, IdentifierNameSyntax Temp) LowerUserDefined(
        BinaryExpressionSyntax binary, string? declared)
    {
        var compilation = _semanticModel?.Compilation;
        var leftName = _names.NextCondition();
        var resultName = declared ?? _names.NextCondition();
        var left = SyntaxFactory.IdentifierName(leftName).WithSpilledTypeSpanFrom(binary, compilation);
        var result = SyntaxFactory.IdentifierName(resultName).WithSpilledTypeSpanFrom(binary, compilation);
        var testArguments = SyntaxFactory.ArgumentList(
            SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(left))
        );
        var test = SyntaxFactory.InvocationExpression(
            SyntaxFactory.IdentifierName(CuriusInternalNames.Lowering.TruthTest),
            testArguments
        ).WithOriginalSpanFrom(binary);
        var operatorKind = binary.IsKind(SyntaxKind.LogicalAndExpression)
            ? SyntaxKind.BitwiseAndExpression
            : SyntaxKind.BitwiseOrExpression;
        var call = SyntaxFactory.BinaryExpression(operatorKind, left, binary.Right.WithoutTrivia())
            .WithOriginalSpanFrom(binary);
        var statements = ImmutableArray.Create<StatementSyntax>(
            LoweringSyntax.DeclareLocal(leftName, TypedDefault(binary)),
            Assign(left, binary.Left),
            LoweringSyntax.DeclareLocal(resultName, TypedDefault(binary)),
            SyntaxFactory.IfStatement(
                test,
                SyntaxFactory.Block(Assign(result, left)),
                SyntaxFactory.ElseClause(SyntaxFactory.Block(Assign(result, call)))
            )
        );
        return (statements, result);
    }

    private static LiteralExpressionSyntax TypedDefault(ExpressionSyntax typed) =>
        SyntaxFactory.LiteralExpression(SyntaxKind.DefaultLiteralExpression).WithOriginalSpanFrom(typed);

    private (ImmutableArray<StatementSyntax> Prefix, IdentifierNameSyntax Temp) Lower(ExpressionSyntax conditional,
        string? declared)
    {
        var name = declared ?? _names.NextCondition();
        // The type of the conditional, which a later rule asks of the temporary (fixed over an array, #2902)
        var temp = SyntaxFactory.IdentifierName(name).WithSpilledTypeSpanFrom(conditional, _semanticModel?.Compilation);

        switch (conditional)
        {
            case BinaryExpressionSyntax binary:
            {
                // var t = left; if (t) / if (!t) { t = right; }
                ExpressionSyntax guard = binary.IsKind(SyntaxKind.LogicalAndExpression)
                    ? temp
                    : SyntaxFactory.PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, temp);
                var statements = ImmutableArray.Create<StatementSyntax>(
                    LoweringSyntax.DeclareLocal(name, binary.Left.WithoutTrivia()),
                    SyntaxFactory.IfStatement(guard, SyntaxFactory.Block(Assign(temp, binary.Right)))
                );
                return (statements, temp);
            }
            case ConditionalExpressionSyntax ternary:
            {
                // var t = default; if (c) { t = whenTrue; } else { t = whenFalse; }
                var typedDefault = SyntaxFactory.LiteralExpression(SyntaxKind.DefaultLiteralExpression)
                    .WithOriginalSpanFrom(ternary);
                var statements = ImmutableArray.Create<StatementSyntax>(
                    LoweringSyntax.DeclareLocal(name, typedDefault),
                    SyntaxFactory.IfStatement(
                        ternary.Condition.WithoutTrivia(),
                        SyntaxFactory.Block(Assign(temp, ternary.WhenTrue)),
                        SyntaxFactory.ElseClause(SyntaxFactory.Block(Assign(temp, ternary.WhenFalse)))
                    )
                );
                return (statements, temp);
            }
            default:
                throw new InvalidOperationException(
                    $"Cannot lower a conditional expression of kind '{conditional.Kind()}'.");
        }
    }

    /// <summary>
    /// The first conditional operator, in evaluation order, of the statement's own expressions whose conditionally
    /// evaluated operand holds a warp primitive or a call that may suspend.
    /// </summary>
    private static ExpressionSyntax? FindConditional(StatementSyntax statement)
    {
        foreach (var node in LoweringSyntax.OwnExpressionNodes(statement))
        {
            if (node is ExpressionSyntax expression && HoldsSplitOnABranch(expression))
            {
                return expression;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is a conditional operator with a split on a branch, which this pass writes
    /// out as an <c>if</c> that assigns a temporary.
    /// </summary>
    internal static bool HoldsSplitOnABranch(ExpressionSyntax expression) => expression switch
    {
        BinaryExpressionSyntax binary =>
            binary.IsKind(SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression) &&
            BarrierHelper.ContainsWarpPrimitive(binary.Right),
        ConditionalExpressionSyntax ternary =>
            BarrierHelper.ContainsWarpPrimitive(ternary.WhenTrue) ||
            BarrierHelper.ContainsWarpPrimitive(ternary.WhenFalse),
        _ => false
    };

    // <target> = <value>;
    private static ExpressionStatementSyntax Assign(IdentifierNameSyntax target, ExpressionSyntax value) =>
        SyntaxFactory.ExpressionStatement(
            SyntaxFactory.AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, target, value.WithoutTrivia())
        );
}
