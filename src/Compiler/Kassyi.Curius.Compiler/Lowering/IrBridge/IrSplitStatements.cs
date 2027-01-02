using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Building;
using Kassyi.Curius.Compiler.Ir.Classifying;
using Kassyi.Curius.Compiler.Ir.Splitting;
using Kassyi.Curius.Compiler.Ir.Statements;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The statements of the IR of one method by the statement of the source they belong to, with the split plan of each
/// one that holds a split (<see cref="IrSplitLoweringPass"/>). A declaration of several locals has one IR statement
/// per local; an expression body has one, which belongs to the expression body.
/// </summary>
internal sealed class IrSplitStatements
{
    private readonly Dictionary<TextSpan, ImmutableArray<IrStatement>.Builder> _bySource = [];
    private readonly Dictionary<TextSpan, SyntaxNode> _sources = [];
    private readonly Dictionary<IrStatement, IrStatementSpillPlan> _plans = [];

    private IrSplitStatements(SyntaxNode root, int treeOrdinal)
    {
        Root = root;
        TreeOrdinal = treeOrdinal;
    }

    /// <summary>The root of the tree of the method in the compilation.</summary>
    public SyntaxNode Root { get; }

    /// <summary>The ordinal of the tree of the method in the compilation.</summary>
    public int TreeOrdinal { get; }

    /// <summary>
    /// Builds, classifies and plans the IR of <paramref name="owner"/>; <see langword="null"/> when
    /// <paramref name="body"/> is not the body of its declaration (a body built by a test) or when no split point of
    /// <paramref name="prepared"/> can be planned on the IR.
    /// </summary>
    /// <param name="model">A semantic model of the tree of <paramref name="body"/>.</param>
    /// <param name="owner">The method that declares <paramref name="body"/>.</param>
    /// <param name="body">The body as written, in a tree of the compilation.</param>
    /// <param name="prepared">The body after its preparation, with its split points annotated.</param>
    /// <param name="form">Where the temporaries of the plans live (the frame of the state machine unless said).</param>
    public static IrSplitStatements? TryCreate(SemanticModel model, IMethodSymbol owner, CSharpSyntaxNode body,
        BlockSyntax prepared, IrSpillForm form = IrSpillForm.Frame)
    {
        var compilation = model.Compilation;
        if (!owner.TryGetDeclaringSyntax<SyntaxNode>(out var declaration) || body.Parent != declaration ||
            !compilation.ContainsSyntaxTree(body.SyntaxTree) || !HasPlannableSplit(prepared))
        {
            return null;
        }

        if (IrBuilder.TryBuild(owner, compilation, CancellationToken.None) is not { } built)
        {
            return null;
        }

        var treeOrdinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, body.SyntaxTree);
        var statements = new IrSplitStatements(body.SyntaxTree.GetRoot(), treeOrdinal);
        statements.AddPlanned(built, compilation, form);
        return statements;
    }

    // Classifies and plans the statements of method, and those inside the statements it keeps opaque (the sections of
    // a switch, a checked block, the lambda of a macro that PreLoweringExpander expands): the plan of a statement needs
    // nothing of the statement around it
    private void AddPlanned(IrMethod method, Compilation compilation, IrSpillForm form)
    {
        // [WHY] The plans refer to the statements of the classified method, a new tree
        var classified = IrClassifier.Classify(method, compilation);
        Add(classified.Body);
        foreach (var plan in IrSpillPlanner.Plan(classified, compilation, form).Statements)
        {
            _plans[plan.Statement] = plan;
            var nested = IrBuilder.TryBuildNested(plan.Statement, method.Symbol, compilation, CancellationToken.None);
            if (nested is not null)
            {
                if (plan.Statement is IrOpaqueStatement
                    {
                        Operation: IUsingDeclarationOperation or IUsingOperation
                    })
                {
                    // [WHY] The declarations of a using belong to the same statement of the source as the opaque
                    // statement, which has no plan of its own
                    _bySource.Remove(StatementOf(Root, plan.Statement.Source.Span).Span);
                    _plans.Remove(plan.Statement);
                }

                AddPlanned(nested, compilation, form);
            }
        }
    }

    /// <summary>
    /// The IR statements of the source statement whose span is <paramref name="source"/>, in the order they run, when
    /// one of them has a plan.
    /// </summary>
    public bool TryGetPlanned(TextSpan source,
        [NotNullWhen(true)] out ImmutableArray<IrStatement>.Builder? statements) =>
        _bySource.TryGetValue(source, out statements) &&
        statements
            .AsStackEnumerable()
            .Any(_plans, static (statement, plans) => plans.ContainsKey(statement));

    /// <summary>The plan of <paramref name="statement"/>, when it holds a split.</summary>
    public bool TryGetPlan(IrStatement statement, [NotNullWhen(true)] out IrStatementSpillPlan? plan) =>
        _plans.TryGetValue(statement, out plan);

    /// <summary>The statement of the source, or the expression body, whose span is <paramref name="source"/>.</summary>
    public SyntaxNode SourceOf(TextSpan source) => _sources[source];

    /// <summary>
    /// The innermost statement of <paramref name="root"/> that holds <paramref name="span"/>, or the expression body
    /// (of the method or of a lambda) that does: the statement of the source an IR statement belongs to.
    /// </summary>
    public static SyntaxNode StatementOf(SyntaxNode root, TextSpan span)
    {
        foreach (var node in root.FindNode(span, getInnermostNodeForTie: true).AncestorsAndSelf())
        {
            if (node is ArrowExpressionClauseSyntax ||
                (node is ExpressionSyntax && node.Parent is LambdaExpressionSyntax lambda && lambda.Body == node) ||
                (node is StatementSyntax && (node is not BlockSyntax || node.Span == span)))
            {
                return node;
            }
        }

        throw new InvalidOperationException($"No statement holds the span {span}.");
    }

    // A block, the branches of an if, the body of a loop and a labeled statement hold statements of their own, as the
    // planner reads them
    private void Add(IrStatement statement)
    {
        switch (statement)
        {
            case IrBlock block:
                foreach (var inner in block.Statements)
                {
                    Add(inner);
                }

                return;
            case IrIf @if:
                AddOwn(@if);
                Add(@if.Then);
                if (@if.Else is { } @else)
                {
                    Add(@else);
                }

                return;
            case IrLoop loop:
                // [WHY] The syntax passes lower the header of a loop, in their second round. The loop is recorded so
                // that a plan of its header is reported as skipped (LoopCondition)
                AddOwn(loop);
                Add(loop.Body);
                return;
            case IrLabeledStatement labeled:
                // The preparation detaches the label of a statement that holds a split (LabeledStatementSplitter)
                if (labeled.Statement is { } labeledStatement)
                {
                    Add(labeledStatement);
                }

                return;
            default:
                AddOwn(statement);
                return;
        }
    }

    private void AddOwn(IrStatement statement)
    {
        var source = StatementOf(Root, statement.Source.Span);
        if (!_bySource.TryGetValue(source.Span, out var list))
        {
            list = ImmutableArray.CreateBuilder<IrStatement>();
            _bySource[source.Span] = list;
            _sources[source.Span] = source;
        }

        list.Add(statement);
    }

    // [WHY] A split point inside a lambda (PreLoweringExpander has expanded those of the macros) or a local function
    // stays to the syntax passes, so a method without any other one has nothing to plan
    private static bool HasPlannableSplit(BlockSyntax prepared) =>
        prepared.DescendantNodes(static node =>
                node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .AsStackEnumerable()
            .Any(static node => node is InvocationExpressionSyntax invocation &&
                                BarrierHelper.IsPhaseBarrier(invocation));
}
