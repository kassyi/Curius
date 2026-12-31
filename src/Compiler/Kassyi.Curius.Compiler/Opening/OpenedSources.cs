namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// The compilation in which the deconstructing assignments of <see cref="DeconstructionScope"/> are plain statements.
/// Roslyn binds the opened trees again, so every later step reads them like source that the user wrote. A compilation
/// without such an assignment, or with the switch off, is its own opened compilation.
/// </summary>
internal static class OpenedSources
{
    private static readonly ConditionalWeakTable<Compilation, Lazy<Opened>> s_opened = new();

    // Trees: from a tree of the user to its opened copy; a tree without an opened statement is not in it
    private sealed record Opened(Compilation Compilation, Dictionary<SyntaxTree, SyntaxTree> Trees);

    // The opened copy of a tree and the statements of the tree that were opened, in the order of the source
    private readonly record struct OpenedTree(SyntaxTree Tree, ImmutableArray<TextSpan> Statements);

    /// <summary>The opened compilation of <paramref name="compilation"/>, made once.</summary>
    public static Compilation Of(Compilation compilation) => Get(compilation).Compilation;

    /// <summary>
    /// The declaration that stands for <paramref name="declaration"/> in the opened compilation, with its semantic model.
    /// </summary>
    public static (T Node, SemanticModel Model) Map<T>(T declaration, SemanticModel model) where T : SyntaxNode
    {
        var opened = Get(model.Compilation);
        if (opened.Compilation == model.Compilation)
        {
            return (declaration, model);
        }

        if (!opened.Trees.TryGetValue(declaration.SyntaxTree, out var tree))
        {
            return (declaration, opened.Compilation.GetCachedSemanticModel(declaration.SyntaxTree));
        }

        var position = OpenedOrigins.ToOpened(tree, declaration.SpanStart);
        for (var node = tree.GetRoot().FindToken(position).Parent; node is not null; node = node.Parent)
        {
            if (node is T found && node.SpanStart == position && node.RawKind == declaration.RawKind)
            {
                return (found, opened.Compilation.GetCachedSemanticModel(tree));
            }
        }

        throw new InvalidOperationException($"no opened node for {declaration.Kind()} at {declaration.SpanStart}");
    }

    private static Opened Get(Compilation compilation) =>
        s_opened.GetValue(compilation, static c => new Lazy<Opened>(() => Create(c))).Value;

    private static Opened Create(Compilation compilation)
    {
        var found = ImmutableArray.CreateBuilder<SyntaxTree>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (DeconstructionScope.IsOn(tree) && HasDeconstruction(tree))
            {
                found.Add(tree);
            }
        }

        if (found.Count == 0)
        {
            return new Opened(compilation, []);
        }

        var candidates = found.ToImmutable();

        // Each tree is opened by itself; only the replacement in the compilation is in order
        var results = new OpenedTree?[candidates.Length];
        Parallel.For(0, results.Length,
            i => results[i] = OpenTree(compilation.GetCachedSemanticModel(candidates[i])));

        var trees = new Dictionary<SyntaxTree, SyntaxTree>();
        var derived = compilation;
        for (var i = 0; i < results.Length; i++)
        {
            if (results[i] is not { } opened)
            {
                continue;
            }

            if (trees.Count == 0 && compilation.Options.SyntaxTreeOptionsProvider is { } provider)
            {
                derived = derived.WithOptions(
                    derived.Options.WithSyntaxTreeOptionsProvider(new OpenedTreeOptions(provider)));
            }

            OpenedOrigins.Register(opened.Tree, candidates[i], opened.Statements);
            derived = derived.ReplaceSyntaxTree(candidates[i], opened.Tree);
            trees.Add(candidates[i], opened.Tree);
        }

        if (derived != compilation)
        {
            // The opened compilation is its own: it is not looked through again
            var itself = new Opened(derived, []);
            s_opened.Add(derived, new Lazy<Opened>(() => itself));
        }

        return new Opened(derived, trees);
    }

    private static bool HasDeconstruction(SyntaxTree tree) =>
        tree.GetRoot().DescendantNodes()
            .AsStackEnumerable()
            .Any(DeconstructionScope.IsDeconstruction);

    private static OpenedTree? OpenTree(SemanticModel model)
    {
        var tree = model.SyntaxTree;
        var root = tree.GetRoot();
        var replacements = new Dictionary<StatementSyntax, ImmutableArray<StatementSyntax>>();
        var statements = ImmutableArray.CreateBuilder<TextSpan>();
        var names = new Dictionary<MethodDeclarationSyntax, OpenedNames>();
        foreach (var node in root.DescendantNodes())
        {
            // An assignment on the list holds no other one: a nested target and a function are not on it
            if (node is not AssignmentExpressionSyntax { Parent: ExpressionStatementSyntax statement } assignment ||
                !DeconstructionScope.IsDeconstruction(assignment) ||
                DeconstructionScope.FindMethod(assignment, model) is not { } method)
            {
                continue;
            }

            if (!names.TryGetValue(method, out var namesOfMethod))
            {
                namesOfMethod = new OpenedNames(method);
                names.Add(method, namesOfMethod);
            }

            replacements.Add(statement, Open(assignment, statement, model, namesOfMethod, statements.Count));
            statements.Add(statement.Span);
        }

        return statements.Count == 0
            ? null
            : new OpenedTree(tree.WithRootAndOptions(new Replacer(replacements).Visit(root), tree.Options),
                statements.ToImmutable());
    }

    private static ImmutableArray<StatementSyntax> Open(AssignmentExpressionSyntax node,
        ExpressionStatementSyntax statement, SemanticModel model, OpenedNames names, int edit)
    {
        try
        {
            return new DeconstructionOpener(model, names, edit).Open(node);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // [WHY] Not swallowed: the statement carries the failure, which the generator reports as CURI0048 at it.
            // Letting it escape would lose the code and the diagnostics of every method (CS8785, AD0001: warnings)
            return
            [
                OpeningFailure.Mark(statement, exception)
                    .WithAdditionalAnnotations(OpenedOrigins.CreateEdit(edit, statement.Span))
            ];
        }
    }

    // Puts the opened statements of a block in the place of the old ones
    private sealed class Replacer(Dictionary<StatementSyntax, ImmutableArray<StatementSyntax>> replacements) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitBlock(BlockSyntax node)
        {
            var visited = base.VisitBlock(node);
            if (visited is not BlockSyntax block ||
                !node.Statements
                    .AsStackEnumerable()
                    .Any(replacements, static (statement, all) => all.ContainsKey(statement)))
            {
                return visited;
            }

            var statements = ImmutableArray.CreateBuilder<StatementSyntax>();
            for (var i = 0; i < node.Statements.Count; i++)
            {
                if (replacements.TryGetValue(node.Statements[i], out var opened))
                {
                    statements.AddRange(opened);
                }
                else
                {
                    statements.Add(block.Statements[i]);
                }
            }

            return block.WithStatements(SyntaxFactory.List(statements));
        }
    }
}
