namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Moves declarations of locals and local functions to an earlier statement of a block around them: each moved local is
/// declared there with its type written out and <c>default(T)</c>, its old declarator becomes an assignment of its value
/// (or goes away without one), and its <c>out</c> argument names it.
/// </summary>
/// <remarks>
/// The callers decide what moves and where: <see cref="StackBodyLocals"/> for a body that a CPU stack runs, and
/// <see cref="UsingDeclarationScopes"/> for the locals that a function called before a <c>using</c> declaration shares
/// with its scope.
/// </remarks>
internal static class LocalDeclarationMover
{
    /// <summary>The block with the moves of <paramref name="plan"/>, whose nodes are nodes of the block.</summary>
    public static BlockSyntax Rewrite(BlockSyntax block, LocalMovePlan plan) =>
        new MoveRewriter(plan).Visit(block) as BlockSyntax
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
    // [WHY] scoped belongs to the local, not to its type: default(scoped Span<T>) does not parse (CS1026), so the default
    // names the type alone
    public static DefaultExpressionSyntax DefaultOf(TypeSyntax type)
    {
        var valueType = type is ScopedTypeSyntax { Type: var scopedType } ? scopedType : type;
        return SyntaxFactory.DefaultExpression(valueType).WithSpilledTypeSpanFrom(valueType);
    }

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

    // Writes the moves: each moved local is declared with its default in front of its anchor; its old declarator becomes
    // an assignment of its value (or goes away without one), and its out argument names it
    private sealed class MoveRewriter(LocalMovePlan plan) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitBlock(BlockSyntax node) =>
            node.WithStatements(RewriteStatements(node.Statements));

        public override SyntaxNode? VisitSwitchSection(SwitchSectionSyntax node) =>
            node.WithLabels(VisitList(node.Labels)).WithStatements(RewriteStatements(node.Statements));

        // out <type> <name> becomes out <name> when the local moves
        public override SyntaxNode? VisitDeclarationExpression(DeclarationExpressionSyntax node) =>
            node.Designation is SingleVariableDesignationSyntax designation &&
            plan.ByDeclaration.ContainsKey(designation)
                ? SyntaxFactory.IdentifierName(designation.Identifier.WithoutTrivia())
                    .WithOriginalSpanFrom(designation)
                    .WithTriviaFrom(node)
                : base.VisitDeclarationExpression(node);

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

                if (statement is LocalDeclarationStatementSyntax declaration &&
                    declaration.Declaration.Variables
                        .AsStackEnumerable()
                        .Any(plan, static (v, p) => p.ByDeclaration.ContainsKey(v)))
                {
                    AddWithoutMovedLocals(declaration, result);
                    continue;
                }

                result.Add(Visit(statement) as StatementSyntax ?? statement);
            }

            return SyntaxFactory.List(result);
        }

        // The declaration without its moved declarators; a moved one with a value becomes <name> = <value>;
        private void AddWithoutMovedLocals(LocalDeclarationStatementSyntax declaration,
            ImmutableArray<StatementSyntax>.Builder result)
        {
            // Each declarator is kept, becomes an assignment, or goes away, so the declarators are an upper bound
            var kept = ImmutableArray.CreateBuilder<VariableDeclaratorSyntax>(declaration.Declaration.Variables.Count);
            var assignments = ImmutableArray.CreateBuilder<StatementSyntax>(declaration.Declaration.Variables.Count);
            foreach (var variable in declaration.Declaration.Variables)
            {
                if (!plan.ByDeclaration.ContainsKey(variable))
                {
                    kept.Add(Visit(variable) as VariableDeclaratorSyntax ?? variable);
                    continue;
                }

                if (variable.Initializer is { Value: var value })
                {
                    // <name> = <value>;
                    var target = SyntaxFactory.IdentifierName(variable.Identifier.WithoutTrivia())
                        .WithOriginalSpanFrom(variable);
                    assignments.Add(SyntaxFactory.ExpressionStatement(
                        SyntaxFactory.AssignmentExpression(
                            SyntaxKind.SimpleAssignmentExpression,
                            target,
                            Visit(value) as ExpressionSyntax ?? value
                        )
                    ));
                }
            }

            // [WHY] The declarators that stay are declared before the values of the moved ones, as C# evaluates a
            // declaration with several declarators from left to right; one that stays after a moved one with a value
            // would change that order
            if (kept.Count > 0 && assignments.Count > 0)
            {
                throw new InvalidOperationException(
                    "Curius: internal error: a declaration keeps some of its locals and moves others " +
                    "with a value (please report this Curius bug).");
            }

            if (kept.Count > 0)
            {
                result.Add(declaration.WithDeclaration(
                    declaration.Declaration.WithVariables(SyntaxFactory.SeparatedList(kept))));
            }

            for (var i = 0; i < assignments.Count; i++)
            {
                result.Add(assignments[i]);
            }
        }
    }
}

/// <summary>One local or local function to move.</summary>
/// <param name="Declaration">
/// A declarator of a local declaration statement, the designation of an <c>out</c> argument, or a local function statement.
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
