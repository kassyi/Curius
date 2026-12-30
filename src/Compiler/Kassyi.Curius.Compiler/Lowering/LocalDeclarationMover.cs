namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Moves declarations of locals and local functions to an earlier statement of a block around them: each moved local is
/// declared there with its type written out and <c>default(T)</c>, its old declarator becomes an assignment of its
/// value (or goes away without one), and its <c>out</c> argument, deconstruction or <c>is</c> pattern assigns it.
/// </summary>
/// <remarks>
/// The callers decide what moves and where: <see cref="StackBodyLocals"/> for a body that a CPU stack runs, and
/// <see cref="UsingDeclarationScopes"/> for the locals that a function called before a <c>using</c> declaration shares
/// with its scope.
/// </remarks>
internal static class LocalDeclarationMover
{
    /// <summary>The block with the moves of <paramref name="plan"/>, whose nodes are nodes of the block.</summary>
    /// <param name="block">The block to rewrite.</param>
    /// <param name="plan">The moves.</param>
    /// <param name="names">The names of the method, for a plan that may move the variable of a pattern.</param>
    public static BlockSyntax Rewrite(BlockSyntax block, LocalMovePlan plan, LoweringTempNames? names = null) =>
        new MoveRewriter(plan, names).Visit(block) as BlockSyntax
        ?? throw new InvalidOperationException("Moving the locals of a block removed the block.");

    /// <summary>
    /// The type of a local written out: the declared type, or for <c>var</c> the type of the local, spelled in full and
    /// mapped to the source of <c>var</c> so that the outputs find its symbol.
    /// </summary>
    // The display format spells nint as nint and drops the annotation of a nullable reference type, which
    // ToCsharpTypeSyntax writes as global::System.IntPtr and with its ?
    public static TypeSyntax WrittenType(TypeSyntax declared, ILocalSymbol local) =>
        declared is IdentifierNameSyntax { IsVar: true } && local.Type.Name != "var"
            ? SyntaxFactory.ParseTypeName(local.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                .WithOriginalSpanFrom(declared)
            : declared.WithoutTrivia();

    // The name token of a declarator or of the designation of an out argument, as the source wrote it
    private static SyntaxToken DeclaredIdentifier(SyntaxNode declaration) => declaration switch
    {
        VariableDeclaratorSyntax declarator => declarator.Identifier.WithoutTrivia(),
        SingleVariableDesignationSyntax designation => designation.Identifier.WithoutTrivia(),
        _ => throw new InvalidOperationException("A moved local has no name.")
    };

    /// <summary><c>default(&lt;type&gt;)</c>, typed for the outputs through the source of the type.</summary>
    // [WHY] scoped belongs to the local, not to its type: default(scoped Span<T>) does not parse (CS1026), so the
    // default names the type alone
    public static DefaultExpressionSyntax DefaultOf(TypeSyntax type)
    {
        var valueType = type is ScopedTypeSyntax { Type: var scopedType } ? scopedType : type;
        return SyntaxFactory.DefaultExpression(valueType).WithSpilledTypeSpanFrom(valueType);
    }

    /// <summary>
    /// The <c>is</c> expression of <paramref name="pattern"/> in <c>x is T v</c> or <c>x is not T v</c>, or
    /// <see langword="null"/> for a declaration pattern anywhere else (a <c>switch</c> case, a nested pattern).
    /// </summary>
    public static IsPatternExpressionSyntax? OwnerOf(DeclarationPatternSyntax pattern) =>
        (IsNegated(pattern) ? pattern.Parent?.Parent : pattern.Parent) as IsPatternExpressionSyntax;

    private static bool IsNegated(DeclarationPatternSyntax pattern) =>
        pattern.Parent is UnaryPatternSyntax { RawKind: (int)SyntaxKind.NotPattern };

    /// <summary>The labels of <paramref name="labeled"/> on an empty statement: <c>L: ;</c>.</summary>
    public static LabeledStatementSyntax WithoutLabeledStatement(LabeledStatementSyntax labeled) =>
        labeled.WithStatement(labeled.Statement is LabeledStatementSyntax inner
            ? WithoutLabeledStatement(inner)
            : SyntaxFactory.EmptyStatement());

    // <type> <name> = default(<type>);
    private static LocalDeclarationStatementSyntax DeclareWithDefault(LocalMove move)
    {
        if (move.Type is not { } declaredType || move.Symbol is not ILocalSymbol local)
        {
            throw new InvalidOperationException("A moved local has no local symbol or type.");
        }

        var type = WrittenType(declaredType, local);
        var declarator = SyntaxFactory.VariableDeclarator(DeclaredIdentifier(move.Declaration))
            .WithInitializer(SyntaxFactory.EqualsValueClause(DefaultOf(type)))
            .WithOriginalSpanFrom(move.Declaration);
        return SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(type, SyntaxFactory.SingletonSeparatedList(declarator))
        ).NormalizeWhitespace();
    }

    // Writes the moves: each moved local is declared with its default in front of its anchor; its old declarator
    // becomes an assignment of its value (or goes away without one), and its out argument names it
    private sealed class MoveRewriter(LocalMovePlan plan, LoweringTempNames? names) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitBlock(BlockSyntax node) =>
            node.WithStatements(RewriteStatements(node.Statements));

        public override SyntaxNode? VisitSwitchSection(SwitchSectionSyntax node) =>
            node.WithLabels(VisitList(node.Labels)).WithStatements(RewriteStatements(node.Statements));

        // out <type> <name> becomes out <name> when the local moves, and var (a, (b, _)) = e becomes (a, (b, _)) = e
        public override SyntaxNode? VisitDeclarationExpression(DeclarationExpressionSyntax node) =>
            node.Designation
                .DescendantNodesAndSelf()
                .AsStackEnumerable()
                .Any(plan, static (designation, p) => p.ByDeclaration.ContainsKey(designation))
                ? AssignTo(node.Designation).WithTriviaFrom(node)
                : base.VisitDeclarationExpression(node);

        private static ExpressionSyntax AssignTo(VariableDesignationSyntax designation)
        {
            switch (designation)
            {
                case SingleVariableDesignationSyntax single:
                    return SyntaxFactory.IdentifierName(single.Identifier.WithoutTrivia()).WithOriginalSpanFrom(single);
                case DiscardDesignationSyntax:
                    // var _, as a plain _ has no symbol in the new tree that says it is a discard
                    return SyntaxFactory.DeclarationExpression(
                        SyntaxFactory.IdentifierName("var").WithTrailingTrivia(SyntaxFactory.Space),
                        SyntaxFactory.DiscardDesignation());
                case ParenthesizedVariableDesignationSyntax parenthesized:
                    var targets = SyntaxFactory.SeparatedList<ArgumentSyntax>();
                    foreach (var variable in parenthesized.Variables)
                    {
                        targets = targets.Add(SyntaxFactory.Argument(AssignTo(variable)));
                    }

                    return SyntaxFactory.TupleExpression(targets).WithOriginalSpanFrom(parenthesized);
                default:
                    throw new InvalidOperationException(
                        $"Cannot assign to a designation of kind '{designation.Kind()}'.");
            }
        }

        // [WHY] A pattern always declares its variable, and C# leaves a variable that was assigned before as it is when
        // the test fails. The pattern keeps a temporary, which the moved local takes only after a match:
        // x is T v      ->  (x is T temp && (v = temp) is T)
        // x is not T v  ->  !(x is T temp && (v = temp) is T)
        // The second test holds, as temp has a value: it makes the assignment a condition
        public override SyntaxNode? VisitIsPatternExpression(IsPatternExpressionSyntax node)
        {
            var isNegated = node.Pattern is UnaryPatternSyntax { RawKind: (int)SyntaxKind.NotPattern };
            var pattern = node.Pattern is UnaryPatternSyntax not && isNegated ? not.Pattern : node.Pattern;
            if (pattern is not DeclarationPatternSyntax
                {
                    Designation: SingleVariableDesignationSyntax designation
                } declaration ||
                !plan.ByDeclaration.ContainsKey(designation))
            {
                return base.VisitIsPatternExpression(node);
            }

            var temporary = SyntaxFactory.Identifier(names?.NextPattern() ??
                throw new InvalidOperationException("Moving the variable of a pattern needs the names of the method."));
            var operand = Visit(node.Expression) as ExpressionSyntax ?? node.Expression;
            var test = node.WithExpression(operand)
                .WithPattern(declaration.WithDesignation(SyntaxFactory.SingleVariableDesignation(temporary)));
            var assignment = SyntaxFactory.ParenthesizedExpression(
                    SyntaxFactory.AssignmentExpression(
                            SyntaxKind.SimpleAssignmentExpression,
                            SyntaxFactory.IdentifierName(designation.Identifier.WithoutTrivia())
                                .WithOriginalSpanFrom(designation),
                            SyntaxFactory.IdentifierName(temporary).WithSpilledTypeSpanFrom(declaration.Type)
                        )
                        .WithSpilledTypeSpanFrom(declaration.Type)
                )
                .WithSpilledTypeSpanFrom(declaration.Type);
            // [WHY] A split point behind the test puts the value of the test into a temporary, whose type comes from
            // the expression: the written one is not in the source, so it names the is expression it stands for
            var both = SyntaxFactory.ParenthesizedExpression(
                SyntaxFactory.BinaryExpression(
                    SyntaxKind.LogicalAndExpression,
                    test.WithoutTrivia(),
                    SyntaxFactory.BinaryExpression(
                            SyntaxKind.IsExpression, assignment, declaration.Type.WithoutTrivia())
                        .WithSpilledTypeSpanFrom(node)
                ).WithSpilledTypeSpanFrom(node)
            ).WithSpilledTypeSpanFrom(node);
            return (isNegated
                    ? (ExpressionSyntax)SyntaxFactory.PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, both)
                        .WithSpilledTypeSpanFrom(node)
                    : both)
                .NormalizeWhitespace()
                .WithTriviaFrom(node);
        }

        private SyntaxList<StatementSyntax> RewriteStatements(SyntaxList<StatementSyntax> statements)
        {
            var result = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count);
            foreach (var statement in statements)
            {
                if (plan.ByAnchor.TryGetValue(statement, out var moves))
                {
                    for (var m = 0; m < moves.Count; m++)
                    {
                        result.Add(moves[m].Declaration is LocalFunctionStatementSyntax function
                            ? Visit(function) as LocalFunctionStatementSyntax ?? function
                            : DeclareWithDefault(moves[m]));
                    }
                }

                if (StateMachineLocalFunctions.GetMoved(statement) is { } movedFunction &&
                    plan.ByDeclaration.ContainsKey(movedFunction))
                {
                    if (StateMachineLocalFunctions.WithoutFunction(statement) is { } remainder)
                    {
                        result.Add(Visit(remainder) as StatementSyntax ?? remainder);
                    }

                    continue;
                }

                var unlabeled = statement;
                while (unlabeled is LabeledStatementSyntax { Statement: var inner })
                {
                    unlabeled = inner;
                }

                if (unlabeled is LocalDeclarationStatementSyntax declaration &&
                    declaration.Declaration.Variables
                        .AsStackEnumerable()
                        .Any(plan, static (v, p) => p.ByDeclaration.ContainsKey(v)))
                {
                    // The label stays in front of the assignments: L: ;
                    if (statement is LabeledStatementSyntax labeled)
                    {
                        result.Add(WithoutLabeledStatement(labeled));
                    }

                    AddWithoutMovedLocals(declaration, result);
                    continue;
                }

                result.Add(Visit(statement) as StatementSyntax ?? statement);
            }

            return SyntaxFactory.List(result);
        }

        // The declaration without its moved declarators; a moved one with a value becomes <name> = <value>; in its
        // place, which splits the declaration, as C# evaluates the declarators from left to right
        private void AddWithoutMovedLocals(LocalDeclarationStatementSyntax declaration,
            ImmutableArray<StatementSyntax>.Builder result)
        {
            var kept = SyntaxFactory.SeparatedList<VariableDeclaratorSyntax>();
            foreach (var variable in declaration.Declaration.Variables)
            {
                if (!plan.ByDeclaration.ContainsKey(variable))
                {
                    kept = kept.Add(Visit(variable) as VariableDeclaratorSyntax ?? variable);
                    continue;
                }

                if (variable.Initializer is { Value: var value })
                {
                    AddDeclaration(declaration, kept, result);
                    kept = [];
                    var target = SyntaxFactory.IdentifierName(variable.Identifier.WithoutTrivia())
                        .WithOriginalSpanFrom(variable);
                    result.Add(SyntaxFactory.ExpressionStatement(
                        SyntaxFactory.AssignmentExpression(
                            SyntaxKind.SimpleAssignmentExpression,
                            target,
                            Visit(value) as ExpressionSyntax ?? value
                        )
                    ));
                }
            }

            AddDeclaration(declaration, kept, result);
        }

        private static void AddDeclaration(LocalDeclarationStatementSyntax declaration,
            SeparatedSyntaxList<VariableDeclaratorSyntax> variables, ImmutableArray<StatementSyntax>.Builder result)
        {
            if (variables.Count > 0)
            {
                result.Add(declaration.WithDeclaration(declaration.Declaration.WithVariables(variables)));
            }
        }
    }
}

/// <summary>One local or local function to move.</summary>
/// <param name="Declaration">
/// A declarator of a local declaration statement, the designation of an <c>out</c> argument, a deconstruction or an
/// <c>is</c> pattern, or a local function statement.
/// </param>
/// <param name="Symbol">The symbol that <paramref name="Declaration"/> declares.</param>
/// <param name="Type">The declared type, or <see langword="null"/> for a local function.</param>
/// <param name="Anchor">The statement of the target scope that the declaration goes in front of.</param>
internal sealed record LocalMove(SyntaxNode Declaration, ISymbol Symbol, TypeSyntax? Type, StatementSyntax Anchor);

/// <summary>The declarations that <see cref="LocalDeclarationMover"/> moves.</summary>
internal sealed class LocalMovePlan
{
    /// <summary>Each move by the declaration it moves.</summary>
    public Dictionary<SyntaxNode, LocalMove> ByDeclaration { get; } = [];

    /// <summary>The moves in front of each statement, in order.</summary>
    public Dictionary<StatementSyntax, ImmutableArray<LocalMove>.Builder> ByAnchor { get; } = [];

    /// <summary>Adds <paramref name="move"/> after the moves in front of the same statement.</summary>
    public void Add(LocalMove move)
    {
        ByDeclaration.Add(move.Declaration, move);
        if (!ByAnchor.TryGetValue(move.Anchor, out var atAnchor))
        {
            atAnchor = ImmutableArray.CreateBuilder<LocalMove>();
            ByAnchor.Add(move.Anchor, atAnchor);
        }

        atAnchor.Add(move);
    }
}
