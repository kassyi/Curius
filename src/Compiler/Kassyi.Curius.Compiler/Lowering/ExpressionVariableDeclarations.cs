namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Declares the locals that an expression declares (<c>out int x</c>, <c>(int a, int b) = …</c>,
/// <c>var (a, b) = …</c>, <c>x is int v</c>) as statements of their own in front of the statement that holds them, so
/// that <see cref="ContextHoister"/> moves them into the frame as it moves any other local.
/// </summary>
/// <remarks>
/// [WHY] A pointer may hold the address of such a local (<c>F(out int x); int* p = &amp;x;</c>) and be read after a
/// barrier. A local that stays on the stack of the state function is gone then, and nothing tells the user. Only a
/// method that can hold a pointer needs this; it covers every local of one that a split point follows in its scope,
/// as no analysis follows the address. A split point outside its scope is no concern: C# ends the variable there too.
/// </remarks>
internal static class ExpressionVariableDeclarations
{
    // Marks the reference to the variable of a pattern itself, which ContextHoister leaves as it is
    private static readonly SyntaxAnnotation s_patternVariable = new("CuriusPatternVariable");

    /// <summary>Whether <paramref name="reference"/> reads the variable that a pattern assigned, not its frame field.</summary>
    public static bool IsPatternVariable(IdentifierNameSyntax reference) => reference.HasAnnotation(s_patternVariable);

    /// <summary>The lowered body with those locals declared as statements.</summary>
    /// <param name="loweredBody">The body after the passes that flatten it, before the hoisting.</param>
    /// <param name="body">The body as the user wrote it.</param>
    /// <param name="semanticModel">The semantic model of the tree of <paramref name="body"/>.</param>
    /// <param name="inFrame">
    /// Receives the variables, all of which must move into the frame. [WHY] Two loops in a row may both declare
    /// <c>x</c> in their conditions, and a pattern goes on declaring its variable; as statements in the same block,
    /// they would declare one name twice (CS0128).
    /// </param>
    /// <param name="refStructs">
    /// The <c>ref struct</c> variables whose memory the frame keeps (<see cref="StackBlockPlan.RefStructs"/>). Another
    /// one cannot be a field of the frame and stays where it is.
    /// </param>
    public static BlockSyntax Declare(BlockSyntax loweredBody, SyntaxNode body, SemanticModel? semanticModel,
        HashSet<ISymbol> inFrame, HashSet<ISymbol> refStructs)
    {
        if (semanticModel == null || semanticModel.SyntaxTree != body.SyntaxTree ||
            body.Parent is not MethodDeclarationSyntax method ||
            semanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol ||
            !ManagedStateMachineAvailability.NeedsUnsafe(symbol, method) ||
            !BarrierHelper.ContainsPhaseBarrier(loweredBody))
        {
            return loweredBody;
        }

        return new Rewriter(semanticModel, inFrame, refStructs).Visit(loweredBody) as BlockSyntax
               ?? throw new InvalidOperationException("Declaring the variables of expressions removed the body.");
    }

    private sealed class Rewriter(SemanticModel model, HashSet<ISymbol> inFrame, HashSet<ISymbol> refStructs)
        : CSharpSyntaxRewriter
    {
        // The declarations that go in front of the statement being visited; null outside a statement list and where no
        // split point follows
        private ImmutableArray<StatementSyntax>.Builder? _declarations;

        // The locals of a lambda or a local function live for one call and never cross a barrier
        public override SyntaxNode VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => node;

        public override SyntaxNode VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => node;

        public override SyntaxNode VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => node;

        public override SyntaxNode VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) => node;

        public override SyntaxNode VisitBlock(BlockSyntax node) =>
            node.WithStatements(VisitStatements(node.Statements));

        public override SyntaxNode VisitSwitchSection(SwitchSectionSyntax node) =>
            node.WithStatements(VisitStatements(node.Statements));

        // foreach ((int a, int b) in e) must declare its variables itself (CS8186); device code rejects it (CURI0003)
        public override SyntaxNode VisitForEachVariableStatement(ForEachVariableStatementSyntax node) =>
            node.WithStatement(Visit(node.Statement) as StatementSyntax ?? node.Statement);

        // out <type> <name>  ->  out <name>;  var (<a>, <b>) = ...  ->  (<a>, <b>) = ...
        public override SyntaxNode? VisitDeclarationExpression(DeclarationExpressionSyntax node) =>
            node switch
            {
                { Parent: ArgumentSyntax, Designation: SingleVariableDesignationSyntax designation }
                    when CanDeclare(designation) => Declare(node.Type, designation).WithTriviaFrom(node),
                { Parent: AssignmentExpressionSyntax, Designation: ParenthesizedVariableDesignationSyntax designation }
                    when CanDeclare(designation) => ToTuple(node.Type, designation).WithOriginalSpanFrom(node)
                        .WithTriviaFrom(node),
                _ => base.VisitDeclarationExpression(node)
            };

        // x is T v      ->  (x is T v && (<frame field v> = v) is var _)
        // x is not T v  ->  !(x is T v && (<frame field v> = v) is var _)
        public override SyntaxNode? VisitIsPatternExpression(IsPatternExpressionSyntax node)
        {
            var isNegated = node.Pattern is UnaryPatternSyntax { RawKind: (int)SyntaxKind.NotPattern };
            var pattern = node.Pattern is UnaryPatternSyntax { RawKind: (int)SyntaxKind.NotPattern } not
                ? not.Pattern
                : node.Pattern;
            if (pattern is not DeclarationPatternSyntax
                {
                    Designation: SingleVariableDesignationSyntax designation
                } declaration ||
                !CanDeclare(designation))
            {
                return base.VisitIsPatternExpression(node);
            }

            var field = Declare(declaration.Type, designation);
            var value = field.WithAdditionalAnnotations(s_patternVariable);
            var copy = SyntaxFactory.IsPatternExpression(
                SyntaxFactory.ParenthesizedExpression(SyntaxFactory.AssignmentExpression(
                    SyntaxKind.SimpleAssignmentExpression, field, value)),
                SyntaxFactory.VarPattern(SyntaxFactory.DiscardDesignation()));
            var test = node
                .WithExpression(Visit(node.Expression) as ExpressionSyntax ?? node.Expression)
                .WithPattern(pattern.WithTriviaFrom(node.Pattern))
                .WithoutTrivia();
            ExpressionSyntax matched = SyntaxFactory.ParenthesizedExpression(
                SyntaxFactory.BinaryExpression(SyntaxKind.LogicalAndExpression, test, copy)).NormalizeWhitespace();
            return (isNegated
                    ? SyntaxFactory.PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, matched)
                    : matched)
                .WithTriviaFrom(node);
        }

        // Whether every variable of the designation can be kept in the frame: a ref struct only as its bytes
        private bool CanDeclare(VariableDesignationSyntax designation) =>
            _declarations != null && designation switch
            {
                SingleVariableDesignationSyntax single =>
                    model.GetSymbol(single) is ILocalSymbol local &&
                    (!local.Type.IsRefLikeType || refStructs.Contains(local)),
                ParenthesizedVariableDesignationSyntax nested => nested.Variables
                    .AsStackEnumerable()
                    .All(CanDeclare),
                _ => true
            };

        // <type> <name>; in front of the statement, and <name>
        private IdentifierNameSyntax Declare(TypeSyntax type, SingleVariableDesignationSyntax designation)
        {
            if (_declarations == null || model.GetSymbol(designation) is not ILocalSymbol local)
            {
                throw new InvalidOperationException($"The variable '{designation}' cannot be declared as a statement.");
            }

            inFrame.Add(local.OriginalDefinition);
            // [WHY] The declaration has no value, so var is written out; the var of var (a, b) is the type of the tuple
            var (declaration, reference) = LoweringSyntax.DeclareOutVariable(
                SyntaxFactory.DeclarationExpression(StackBodyLocals.WrittenType(type, local), designation), designation);
            _declarations.Add(declaration);
            return reference;
        }

        // (<a>, (<b>, var _))
        private TupleExpressionSyntax ToTuple(TypeSyntax type, ParenthesizedVariableDesignationSyntax designation)
        {
            var elements = SyntaxFactory.SeparatedList<ArgumentSyntax>();
            foreach (var variable in designation.Variables)
            {
                elements = elements.Add(SyntaxFactory.Argument(variable switch
                {
                    SingleVariableDesignationSyntax single => Declare(type, single),
                    ParenthesizedVariableDesignationSyntax nested => ToTuple(type, nested),
                    _ => SyntaxFactory.DeclarationExpression(
                        SyntaxFactory.IdentifierName(SyntaxFactory.Identifier("var").WithTrailingTrivia(SyntaxFactory.Space)),
                        SyntaxFactory.DiscardDesignation())
                }));
            }

            return SyntaxFactory.TupleExpression(elements);
        }

        private SyntaxList<StatementSyntax> VisitStatements(SyntaxList<StatementSyntax> statements)
        {
            var outer = _declarations;
            var result = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count);
            var lastSplit = LastSplitPoint(statements);
            for (var i = 0; i < statements.Count; i++)
            {
                var statement = statements[i];
                var declarations = ImmutableArray.CreateBuilder<StatementSyntax>();
                _declarations = i <= lastSplit ? declarations : null;
                var visited = Visit(statement) as StatementSyntax ?? statement;
                if (declarations.Count > 0 && visited is LabeledStatementSyntax labeled)
                {
                    // [WHY] A jump to the label also runs what the statement needs, so the label stays in front
                    result.Add(labeled.WithStatement(declarations[0]));
                    declarations.RemoveAt(0);
                    declarations.Add(labeled.Statement);
                }
                else
                {
                    declarations.Add(visited);
                }

                result.AddRange(declarations);
            }

            _declarations = outer;
            return SyntaxFactory.List(result);
        }

        // The index of the last statement that holds a barrier or a label, which may start a state; -1 without one
        private static int LastSplitPoint(SyntaxList<StatementSyntax> statements)
        {
            var last = statements.Count - 1;
            while (last >= 0 && statements[last] is not LabeledStatementSyntax &&
                   !BarrierHelper.ContainsPhaseBarrier(statements[last]))
            {
                last--;
            }

            return last;
        }
    }
}
