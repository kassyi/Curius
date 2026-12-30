using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Splitting;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Writes out, on the IR, the statements of a prepared body whose split plan the IR decides (stage 1 of #1561): every
/// operand C# evaluates before a split goes into a temporary, in the order C# evaluates it, and every split goes to the
/// top of a statement. The statements written are marked with
/// <see cref="LoweringAnnotations.IrLoweredAnnotationKind"/>, which the syntax-based passes that do the same
/// (<see cref="ConditionalEvaluationRewriter"/>, <see cref="WarpInstructionRewriter"/>) leave as they are; every other
/// statement stays to them.
/// </summary>
/// <remarks>
/// The unit is one statement of the source, reached through blocks (those of <see langword="unsafe"/> too), the
/// branches of an <see langword="if"/>, the body of a loop, a label and the sections of a <see langword="switch"/>. The
/// header of a loop stays to the syntax passes (<see cref="IrSpillApplySkip.LoopCondition"/>), and so do the operand of
/// a <see langword="switch"/> and every statement inside another opaque node of the IR (a <c>try</c>, a <c>using</c>, a
/// <c>fixed</c>, a <see langword="checked"/> or <see langword="unchecked"/> block, a lambda). The body of a macro is
/// reached where <see cref="PreLoweringExpander"/> put its statements; a guarded declaration that
/// <see cref="SyncGridExpansion"/> split is reached as one assignment per declarator. A statement is written out when
/// all of these hold: the plan of each of its IR statements has no fallback; the prepared statement is the statement of
/// the source (no expansion, removal or mutant switch changed it); the plan can be applied
/// (<see cref="IrSpillRewriter"/>); every operand evaluated into a <c>var</c> temporary can be copied out of its
/// statement (<see cref="IrOperandCopies"/>); the split annotations of the syntax agree with the splits of the IR,
/// before and after the statement is written (<see cref="IrSplitAnnotationCheck"/>); and every node has syntax to copy
/// (<see cref="IrLoweredSyntaxPrinter"/>). The reason for each other statement is kept in <see cref="Outcomes"/>.
/// </remarks>
/// <param name="semanticModel">A semantic model of the tree of <paramref name="body"/>.</param>
/// <param name="owner">The kernel or device function that declares <paramref name="body"/>.</param>
/// <param name="body">The body as written, in a tree of the compilation.</param>
/// <param name="names">The names of the temporaries of the method, shared with the syntax passes.</param>
/// <param name="form">Where the temporaries live: the frame of the state machine unless said.</param>
internal sealed class IrSplitLoweringPass(SemanticModel semanticModel, IMethodSymbol owner, CSharpSyntaxNode body,
    LoweringTempNames names, IrSpillForm form = IrSpillForm.Frame) : IBlockLoweringPass
{
    private static readonly SyntaxAnnotation s_irLowered = new(LoweringAnnotations.IrLoweredAnnotationKind);

    private readonly SemanticModel _semanticModel = semanticModel;
    private readonly LoweringTempNames _names = names;
    private readonly ImmutableArray<IrSplitLoweringOutcome>.Builder _outcomes =
        ImmutableArray.CreateBuilder<IrSplitLoweringOutcome>();

    /// <summary>What was done with each statement of the source whose IR statements hold a split.</summary>
    public IReadOnlyList<IrSplitLoweringOutcome> Outcomes => _outcomes;

    /// <summary>The <c>using</c>s of the body that <see cref="Rewrite"/> left to the syntax passes.</summary>
    public UsingSplitDecision Usings { get; private set; } = UsingSplitDecision.Unknown;

    /// <summary>
    /// The split points in the resources of a <c>using</c> that the syntax passes would run out of the C# order
    /// (<see cref="UsingSplitOrder.FindUnordered"/>).
    /// </summary>
    public ImmutableArray<InvocationExpressionSyntax> UnorderedUsingSplits { get; private set; } =
        ImmutableArray<InvocationExpressionSyntax>.Empty;

    /// <summary>
    /// The split points that stay on the state machine only when the kernel keeps the C# order everywhere
    /// (<see cref="UsingSplitOrder.FindAroundUsing"/>).
    /// </summary>
    public ImmutableArray<InvocationExpressionSyntax> SplitsAroundUsing { get; private set; } =
        ImmutableArray<InvocationExpressionSyntax>.Empty;

    /// <summary>Whether every split of the body is known to keep the C# order.</summary>
    public bool KeepsOrder { get; private set; }

    /// <summary>Writes out the statements of the prepared body <paramref name="block"/> that the IR plans.</summary>
    public BlockSyntax Rewrite(BlockSyntax block)
    {
        var rewritten = RewritePlanned(block);
        // [WHY] Read from the output, whatever the reason a using was left for: no IR, no plan, or a plan not applied
        Usings = UsingSplitDecision.Read(rewritten,
            SemanticModelExtensions.GetSyntaxTreeOrdinal(_semanticModel.Compilation, body.SyntaxTree));
        UnorderedUsingSplits = UsingSplitOrder.FindUnordered(rewritten, _semanticModel);
        SplitsAroundUsing = UsingSplitOrder.FindAroundUsing(block);
        KeepsOrder = UsingSplitOrder.IsKept(block, rewritten, _semanticModel);
        return rewritten;
    }

    private BlockSyntax RewritePlanned(BlockSyntax block)
    {
        if (IrSplitStatements.TryCreate(_semanticModel, owner, body, block, form) is not { } statements)
        {
            return block;
        }

        return new Writer(this, statements, CountSources(block, statements)).RewriteBlock(block);
    }

    // How many statements of the prepared body stand for each statement of the source, or for each declarator of a
    // declaration that the expansion of Gpu.SyncGrid(body) split: more than one after an expansion
    private static Dictionary<TextSpan, int> CountSources(BlockSyntax block, IrSplitStatements statements)
    {
        var counts = new Dictionary<TextSpan, int>();
        foreach (var node in block.DescendantNodes())
        {
            if (node is StatementSyntax statement &&
                SourceSpanOf(statement, statements.TreeOrdinal) is { } source)
            {
                var span = SplitDeclaratorOf(statement, statements)?.Span ?? source;
                counts[span] = counts.TryGetValue(span, out var count) ? count + 1 : 1;
            }
        }

        return counts;
    }

    // The span of the statement of the source that statement stands for; null for the guard that a Gpu.SyncGrid(body)
    // puts around a statement (SyncGridExpansion), which carries the span of the statement it holds
    private static TextSpan? SourceSpanOf(StatementSyntax statement, int treeOrdinal)
    {
        var span = IrSyntaxIndex.OriginalSpanOf(statement, treeOrdinal);
        return statement is IfStatementSyntax { Statement: BlockSyntax block } &&
               block.Statements
                   .AsStackEnumerable()
                   .Any((span, treeOrdinal), static (inner, guard) =>
                       IrSyntaxIndex.OriginalSpanOf(inner, guard.treeOrdinal) == guard.span)
            ? null
            : span;
    }

    // The declarator of the source that statement, <name> = <initializer>;, initializes: SyncGridExpansion declares a
    // guarded local before the guard and assigns its initializer in the guard. The name has the span of the declarator
    private static VariableDeclaratorSyntax? SplitDeclaratorOf(StatementSyntax statement,
        IrSplitStatements statements) =>
        statement is ExpressionStatementSyntax
        {
            Expression: AssignmentExpressionSyntax { Left: IdentifierNameSyntax name }
        } &&
        IrSyntaxIndex.OriginalSpanOf(name, statements.TreeOrdinal) is { } span
            ? statements.Root.FindNode(span, getInnermostNodeForTie: true) as VariableDeclaratorSyntax
            : null;

    // Walks the statement lists and the embedded statements of one body
    private sealed class Writer(IrSplitLoweringPass pass, IrSplitStatements statements,
        Dictionary<TextSpan, int> sourceCounts)
    {
        // Whether the statement being rewritten is in the scope of a using
        private bool _isInUsingScope;

        public BlockSyntax RewriteBlock(BlockSyntax block) => block.WithStatements(RewriteList(block.Statements));

        private SyntaxList<StatementSyntax> RewriteList(SyntaxList<StatementSyntax> list)
        {
            var rewritten = ImmutableArray.CreateBuilder<StatementSyntax>(list.Count);
            var isOuterInUsingScope = _isInUsingScope;
            foreach (var statement in list)
            {
                _isInUsingScope |= UsingTranspiler.IsUsingDeclaration(EarlierLocalFunctions.Unlabel(statement));
                rewritten.AddRange(RewriteStatement(statement, out _));
            }

            _isInUsingScope = isOuterInUsingScope;
            return SyntaxFactory.List(rewritten);
        }

        // The statements that replace statement: what the IR wrote, or statement with its nested statements rewritten
        private ImmutableArray<StatementSyntax>.Builder RewriteStatement(StatementSyntax statement, out bool lowered)
        {
            lowered = false;
            if (SourceSpanOf(statement, statements.TreeOrdinal) is { } source &&
                !IsDeclarationWithoutInitializer(statement) &&
                statements.TryGetPlanned(source, out var irStatements) &&
                TrySelect(irStatements, SplitDeclaratorOf(statement, statements), out var selected))
            {
                var usingStatement = statement as UsingStatementSyntax;
                var outcome = Lower(usingStatement is null ? statement : ToResourceStatement(usingStatement), source,
                    selected, ownsScope: usingStatement is not null, out var remainingIf);
                pass._outcomes.Add(outcome);
                if (outcome.IsLowered)
                {
                    lowered = true;
                    if (usingStatement is not null)
                    {
                        return ToNestedUsings(outcome.Printed, usingStatement);
                    }

                    // [WHY] An if whose condition the IR wrote keeps its branches, whose statements have plans of
                    // their own; the if itself is not marked, and its condition holds no split any more
                    var printed = ImmutableArray.CreateBuilder<StatementSyntax>(outcome.Printed.Length);
                    foreach (var written in outcome.Printed)
                    {
                        printed.Add(written == remainingIf
                            ? Descend(written)
                            : written.WithAdditionalAnnotations(s_irLowered));
                    }

                    return printed;
                }
            }

            var unchanged = ImmutableArray.CreateBuilder<StatementSyntax>(1);
            unchanged.Add(Descend(statement));
            return unchanged;
        }

        // using (T a = e, b = f) S  ->  T a = e, b = f;     using (e) S  ->  return e;
        private static StatementSyntax ToResourceStatement(UsingStatementSyntax node) =>
            node.Declaration is { } resources
                ? SyntaxFactory.LocalDeclarationStatement(resources).WithOriginalSpanFrom(node)
                : SyntaxFactory.ReturnStatement(node.Expression).WithOriginalSpanFrom(node);

        // <temporaries of a> T a = e'; <temporaries of b> T b = f';
        //   ->  <temporaries of a> using (T a = e') { <temporaries of b> using (T b = f') S }
        // [WHY] C# scopes a variable that an initializer declares (out var q) to the using statement. The temporaries
        // stand before the using, so that variable is declared at the head of one block around both: no name leaks to
        // the statements after the using, and the variable is a local that the state machine keeps
        private ImmutableArray<StatementSyntax>.Builder ToNestedUsings(ImmutableArray<StatementSyntax> printed,
            UsingStatementSyntax node)
        {
            var resources = node.Declaration ?? (SyntaxNode?)node.Expression ??
                throw new InvalidOperationException("A using statement has neither a declaration nor an expression.");
            var body = Descend(node) is UsingStatementSyntax { Statement: var inner }
                ? inner
                : node.Statement;
            var declared = ImmutableArray.CreateBuilder<StatementSyntax>();
            var statements = printed.ToBuilder();
            if (DeclaresVariables(resources))
            {
                for (var i = 0; i < statements.Count; i++)
                {
                    statements[i] = MoveOutDeclarations(statements[i], declared);
                }
            }

            var following = ImmutableArray.CreateBuilder<StatementSyntax>();
            following.Add(body);
            for (var i = statements.Count - 1; i >= 0; i--)
            {
                var resource = statements[i] switch
                {
                    LocalDeclarationStatementSyntax { Declaration: var declaration } when
                        node.Declaration is { } variables && Declares(variables, declaration) =>
                        node.WithDeclaration(declaration),
                    ReturnStatementSyntax { Expression: { } value } => node.WithExpression(value),
                    _ => null
                };
                if (resource is not null)
                {
                    var statement = following is [var single] ? single : SyntaxFactory.Block(following);
                    following = ImmutableArray.CreateBuilder<StatementSyntax>();
                    following.Add(UsingSplitDecision.MarkWritten(resource.WithStatement(statement)));
                }
                else
                {
                    following.Insert(0, statements[i].WithAdditionalAnnotations(s_irLowered));
                }
            }

            if (!DeclaresVariables(resources))
            {
                return following;
            }

            for (var i = declared.Count - 1; i >= 0; i--)
            {
                following.Insert(0, declared[i].WithAdditionalAnnotations(s_irLowered));
            }

            var scope = ImmutableArray.CreateBuilder<StatementSyntax>(1);
            scope.Add(SyntaxFactory.Block(following));
            return scope;
        }

        private static SyntaxNode Unwrap(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized)
            {
                expression = parenthesized.Expression;
            }

            return expression;
        }

        private static bool DeclaresVariables(SyntaxNode node) =>
            node.DescendantNodes(static node => node is not AnonymousFunctionExpressionSyntax)
                .AsStackEnumerable()
                .Any(static node => node is SingleVariableDesignationSyntax);

        private static bool DeclaresOtherThanOutArguments(SyntaxNode node) =>
            node.DescendantNodes(static node => node is not AnonymousFunctionExpressionSyntax)
                .AsStackEnumerable()
                .Any(static node => node is SingleVariableDesignationSyntax &&
                                    node.Parent is not DeclarationExpressionSyntax { Parent: ArgumentSyntax
                                    {
                                        RefKindKeyword.RawKind: (int)SyntaxKind.OutKeyword
                                    } });

        // statement with x for each argument out <type> x, whose declaration <type> x; is added to declared. The
        // printer did the same for the calls that split
        private static StatementSyntax MoveOutDeclarations(StatementSyntax statement,
            ImmutableArray<StatementSyntax>.Builder declared)
        {
            var replacements = new Dictionary<SyntaxNode, SyntaxNode>();
            foreach (var node in statement.DescendantNodes(
                         static node => node is not AnonymousFunctionExpressionSyntax))
            {
                if (node is DeclarationExpressionSyntax
                    {
                        Parent: ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.OutKeyword },
                        Designation: SingleVariableDesignationSyntax designation
                    } declaration)
                {
                    var (local, reference) = LoweringSyntax.DeclareOutVariable(declaration, designation);
                    declared.Add(local);
                    replacements.Add(declaration, reference);
                }
            }

            return replacements.Count == 0
                ? statement
                : statement.ReplaceNodes(replacements.Keys, (original, _) => replacements[original]);
        }

        private static bool Declares(VariableDeclarationSyntax resources, VariableDeclarationSyntax declaration) =>
            resources.Variables
                .AsStackEnumerable()
                .Any(declaration.Variables[0].Identifier.ValueText,
                    static (variable, name) => variable.Identifier.ValueText == name);

        // <type> <name>;: it runs nothing, and SyncGridExpansion leaves one with the span of the declaration it split
        private static bool IsDeclarationWithoutInitializer(StatementSyntax statement) =>
            statement is LocalDeclarationStatementSyntax declaration &&
            declaration.Declaration.Variables
                .AsStackEnumerable()
                .All(static variable => variable.Initializer is null);

        // The IR statement of declarator, when the prepared statement stands for one declarator of a declaration;
        // otherwise all of irStatements. False when that one statement has no plan
        private bool TrySelect(ImmutableArray<IrStatement>.Builder irStatements, VariableDeclaratorSyntax? declarator,
            out ImmutableArray<IrStatement>.Builder selected)
        {
            selected = irStatements;
            if (declarator is null)
            {
                return true;
            }

            selected = ImmutableArray.CreateBuilder<IrStatement>(1);
            foreach (var irStatement in irStatements)
            {
                if (irStatement.Source.Span == declarator.Span && statements.TryGetPlan(irStatement, out _))
                {
                    selected.Add(irStatement);
                }
            }

            return selected.Count > 0;
        }

        private StatementSyntax Descend(StatementSyntax statement) => statement switch
        {
            BlockSyntax block => RewriteBlock(block),
            IfStatementSyntax @if => @if
                .WithStatement(RewriteEmbedded(@if.Statement))
                .WithElse(@if.Else?.WithStatement(RewriteEmbedded(@if.Else.Statement))),
            WhileStatementSyntax @while => @while.WithStatement(RewriteEmbedded(@while.Statement)),
            DoStatementSyntax @do => @do.WithStatement(RewriteEmbedded(@do.Statement)),
            ForStatementSyntax @for => @for.WithStatement(RewriteEmbedded(@for.Statement)),
            CommonForEachStatementSyntax forEach => forEach.WithStatement(RewriteEmbedded(forEach.Statement)),
            UsingStatementSyntax @using => RewriteScope(@using),
            UnsafeStatementSyntax @unsafe => @unsafe.WithBlock(RewriteBlock(@unsafe.Block)),
            CheckedStatementSyntax @checked => @checked.WithBlock(RewriteBlock(@checked.Block)),
            // The statement of a label that still has one holds no split itself (LabeledStatementSplitter)
            LabeledStatementSyntax labeled => labeled.WithStatement(Descend(labeled.Statement)),
            SwitchStatementSyntax @switch => RewriteSections(@switch),
            _ => statement
        };

        private UsingStatementSyntax RewriteScope(UsingStatementSyntax node)
        {
            var isOuterInUsingScope = _isInUsingScope;
            _isInUsingScope = true;
            var rewritten = node.WithStatement(RewriteEmbedded(node.Statement));
            _isInUsingScope = isOuterInUsingScope;
            return rewritten;
        }

        private SwitchStatementSyntax RewriteSections(SwitchStatementSyntax node)
        {
            var sections = ImmutableArray.CreateBuilder<SwitchSectionSyntax>(node.Sections.Count);
            foreach (var section in node.Sections)
            {
                sections.Add(section.WithStatements(RewriteList(section.Statements)));
            }

            return node.WithSections(SyntaxFactory.List(sections));
        }

        // A branch or a loop body without braces gets a block when the IR writes it out
        private StatementSyntax RewriteEmbedded(StatementSyntax statement)
        {
            if (statement is BlockSyntax block)
            {
                return RewriteBlock(block);
            }

            var rewritten = RewriteStatement(statement, out var lowered);
            return lowered ? SyntaxFactory.Block(rewritten) : rewritten[0];
        }

        private IrSplitLoweringOutcome Lower(StatementSyntax statement, TextSpan source,
            ImmutableArray<IrStatement>.Builder irStatements, bool ownsScope, out IfStatementSyntax? remainingIf)
        {
            remainingIf = null;
            var plans = Plans(irStatements);
            foreach (var plan in plans)
            {
                if (plan.Fallback != IrSpillFallback.None)
                {
                    return Left(source, plan.Fallback, IrSpillApplySkip.None, plans);
                }
            }

            // [WHY] Only an out argument can be declared apart from the expression that assigns it. A pattern variable
            // stays inside the expression, where the state machine loses it at the split, so its using is refused
            if (ownsScope && DeclaresOtherThanOutArguments(statement))
            {
                return Left(source, IrSpillFallback.None, IrSpillApplySkip.NotMapped, plans);
            }

            // The plan saves no constructor or setter that runs before the split of a later member (#3321)
            if (ownsScope && UsingSplitOrder.RunsMemberBeforeSplit(statement, pass._semanticModel))
            {
                return Left(source, IrSpillFallback.None, IrSpillApplySkip.NotMapped, plans);
            }

            // The same as for a pattern variable above, for a using declaration and the scope of a using, which run on
            // stacks then (UsingSplitOrder.FindUnordered)
            if (_isInUsingScope && UsingSplitOrder.ReadsPatternVariableAtSplit(statement))
            {
                return Left(source, IrSpillFallback.None, IrSpillApplySkip.NotMapped, plans);
            }

            var skip = Check(statement, source, irStatements, plans, out var lowered);
            if (skip != IrSpillApplySkip.None)
            {
                return Left(source, IrSpillFallback.None, skip, plans);
            }

            // [WHY] A using whose resource is the split itself would keep the split in its head, where nothing splits
            if (ownsScope && statement is ReturnStatementSyntax { Expression: { } head } &&
                Unwrap(head) is InvocationExpressionSyntax call && BarrierHelper.IsPhaseBarrier(call))
            {
                return Left(source, IrSpillFallback.None, IrSpillApplySkip.NotMapped, plans);
            }

            var index = IrSyntaxIndex.Build(statement, statements.TreeOrdinal);
            if (!plans
                    .AsStackEnumerable()
                    .All(index, static (plan, syntax) => IrSplitAnnotationCheck.SplitsAreAnnotated(plan.Steps, syntax)))
            {
                return Left(source, IrSpillFallback.None, IrSpillApplySkip.SplitAnnotationMismatch, plans);
            }

            // [WHY] The names are taken from a copy and kept only when the whole statement is written, so a statement
            // left to the syntax passes takes no number
            var fork = pass._names.Fork();
            var printer = new IrLoweredSyntaxPrinter(index, fork, pass._semanticModel, ownsScope);
            var output = ImmutableArray.CreateBuilder<StatementSyntax>();
            if (!TryPrint(statement, irStatements, lowered, printer, output, out remainingIf))
            {
                remainingIf = null;
                return Left(source, IrSpillFallback.None, IrSpillApplySkip.NotMapped, plans);
            }

            if (!output
                    .AsStackEnumerable()
                    .All(remainingIf, static (printed, @if) =>
                        IrSplitAnnotationCheck.SplitsAreAtTheTop(printed, conditionOnly: printed == @if)))
            {
                remainingIf = null;
                return Left(source, IrSpillFallback.None, IrSpillApplySkip.SplitAnnotationMismatch, plans);
            }

            pass._names.Adopt(fork);
            return new IrSplitLoweringOutcome(source, IrSpillFallback.None, IrSpillApplySkip.None, plans,
                output.ToImmutableArray());
        }

        private ImmutableArray<IrStatementSpillPlan> Plans(ImmutableArray<IrStatement>.Builder irStatements)
        {
            var plans = ImmutableArray.CreateBuilder<IrStatementSpillPlan>(irStatements.Count);
            foreach (var irStatement in irStatements)
            {
                if (statements.TryGetPlan(irStatement, out var plan))
                {
                    plans.Add(plan);
                }
            }

            return plans.ToImmutable();
        }

        // The conditions that do not need the output: the prepared statement, the rewrite and the operand types
        private IrSpillApplySkip Check(StatementSyntax statement, TextSpan source,
            ImmutableArray<IrStatement>.Builder irStatements, ImmutableArray<IrStatementSpillPlan> plans,
            out Dictionary<IrStatement, IrLoweredStatement> lowered)
        {
            lowered = [];
            var declarator = SplitDeclaratorOf(statement, statements);
            if ((sourceCounts.TryGetValue(declarator?.Span ?? source, out var count) && count != 1) ||
                !IsSourceStatement(statement, declarator ?? statements.SourceOf(source)))
            {
                return IrSpillApplySkip.PreparedSyntaxDiffers;
            }

            if (irStatements.Count > 1 &&
                (statement is not LocalDeclarationStatementSyntax declaration ||
                 declaration.Declaration.Variables.Count != irStatements.Count ||
                 !irStatements
                     .AsStackEnumerable()
                     .All(static irStatement => irStatement is IrLocalDeclaration)))
            {
                return IrSpillApplySkip.NotMapped;
            }

            foreach (var plan in plans)
            {
                var application = IrSpillRewriter.Apply(plan);
                if (!application.TryGetLowered(out var loweredStatement))
                {
                    return application.Skip;
                }

                lowered[plan.Statement] = loweredStatement;
            }

            foreach (var plan in plans)
            {
                var skip = IrOperandCopies.Check(plan.Steps, statements.Root, pass._semanticModel);
                if (skip != IrSpillApplySkip.None)
                {
                    return skip;
                }
            }

            return IrSpillApplySkip.None;
        }

        private static bool TryPrint(StatementSyntax statement, ImmutableArray<IrStatement>.Builder irStatements,
            Dictionary<IrStatement, IrLoweredStatement> lowered, IrLoweredSyntaxPrinter printer,
            ImmutableArray<StatementSyntax>.Builder output, out IfStatementSyntax? remainingIf)
        {
            remainingIf = null;
            foreach (var irStatement in irStatements)
            {
                if (lowered.TryGetValue(irStatement, out var loweredStatement))
                {
                    if (!printer.TryPrint(loweredStatement, statement, output, out var remaining))
                    {
                        return false;
                    }

                    remainingIf = irStatement is IrIf ? remaining as IfStatementSyntax : null;
                }
                else if (irStatement is IrLocalDeclaration local &&
                         statement is LocalDeclarationStatementSyntax declaration &&
                         printer.TryPrintDeclarator(local, declaration, out var printed))
                {
                    output.Add(printed);
                }
                else
                {
                    return false;
                }
            }

            return true;
        }

        // [WHY] One structural comparison covers every pass that changes a statement before this one: the expansions,
        // the removal of calls C# removes and of Stryker's switches. An expression body is the synthesized statement
        // of its expression.
        private bool IsSourceStatement(StatementSyntax statement, SyntaxNode source)
        {
            var prepared = WithMacroParameters(statement, source);
            return IsEquivalent(prepared, source) ||
                   (WithMovedOutVariables(source) is { } moved && IsEquivalent(prepared, moved));
        }

        // source with out <name> for each out variable it declares, as SyncGridExpansion writes a guarded statement;
        // null when it declares none
        private static SyntaxNode? WithMovedOutVariables(SyntaxNode source)
        {
            if (source is ExpressionSyntax body)
            {
                // The expression body of a macro lambda is a statement of its own once the macro is expanded; the
                // statement around it is the call of the macro, whose variables end at the lambda
                source = SyntaxFactory.ExpressionStatement(body);
            }

            var statement = source.FirstAncestorOrSelf<StatementSyntax>();
            if (statement is null)
            {
                return null;
            }

            var variables = ImmutableArray.CreateBuilder<DeclarationExpressionSyntax>();
            SyncGridBody.AddMovedOutVariables(statement, variables);
            for (var i = variables.Count - 1; i >= 0; i--)
            {
                if (!source.Span.Contains(variables[i].Span))
                {
                    variables.RemoveAt(i);
                }
            }

            return variables.Count == 0 ? null : SyncGridBody.RewriteOutVariables(source, variables);
        }

        private static bool IsEquivalent(StatementSyntax prepared, SyntaxNode source) =>
            source switch
            {
                ArrowExpressionClauseSyntax arrow => prepared switch
                {
                    ReturnStatementSyntax { Expression: { } returned } =>
                        returned.IsEquivalentTo(arrow.Expression, false),
                    ExpressionStatementSyntax expression =>
                        expression.Expression.IsEquivalentTo(arrow.Expression, false),
                    _ => false
                },
                // The expression body of a macro lambda
                ExpressionSyntax body => prepared is ExpressionStatementSyntax expression &&
                                         expression.Expression.IsEquivalentTo(body, false),
                // The assignment that SyncGridExpansion splits from a declaration (SplitDeclaratorOf)
                VariableDeclaratorSyntax { Initializer: { } initializer } =>
                    prepared is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax assignment } &&
                    assignment.Right.IsEquivalentTo(initializer.Value, false),
                // [WHY] Only the condition is written out; the statements of the branches are compared on their own,
                // so an expansion in a branch does not leave the condition to the syntax passes
                // The body of a using is compared on its own, as the branches of an if are
                UsingStatementSyntax { Declaration: { } resources } =>
                    prepared is LocalDeclarationStatementSyntax declaration &&
                    declaration.Declaration.IsEquivalentTo(resources, false),
                UsingStatementSyntax { Expression: { } resource } =>
                    prepared is ReturnStatementSyntax { Expression: { } value } &&
                    value.IsEquivalentTo(resource, false),
                IfStatementSyntax @if => prepared is IfStatementSyntax preparedIf &&
                                         preparedIf.Condition.IsEquivalentTo(@if.Condition, false),
                _ => prepared.IsEquivalentTo(source, topLevel: false)
            };

        // statement with the references to macro parameters that the expansion of the macro replaced
        // (MacroLambdaSubstituter), as source has them
        private StatementSyntax WithMacroParameters(StatementSyntax statement, SyntaxNode source)
        {
            var references = new Dictionary<SyntaxNode, SyntaxNode>();
            foreach (var node in statement.GetAnnotatedNodes(LoweringAnnotations.MacroParameterSpanAnnotationKind))
            {
                foreach (var span in IrSyntaxIndex.MacroParameterSpansOf(node, statements.TreeOrdinal))
                {
                    if (source.Span.Contains(span))
                    {
                        references[node] = source.FindNode(span, getInnermostNodeForTie: true);
                    }
                }
            }

            return references.Count == 0
                ? statement
                : statement.ReplaceNodes(references.Keys, (node, _) => references[node]);
        }

        private static IrSplitLoweringOutcome Left(TextSpan source, IrSpillFallback fallback, IrSpillApplySkip skip,
            ImmutableArray<IrStatementSpillPlan> plans) =>
            new(source, fallback, skip, plans, ImmutableArray<StatementSyntax>.Empty);
    }
}
