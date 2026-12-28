using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Locals;

/// <summary>
/// What <see cref="LocalFunctionOrder"/> needs to write the local functions of a statement list: which statements use
/// which local functions, and which local functions call themselves or each other. Plain data, computed once per
/// statement list, so that the writer decides nothing.
/// </summary>
/// <remarks>
/// A statement uses a local function when an identifier of its tree names it (same name, same region and, when the
/// model binds it, the same symbol). A local function is recursive when its uses lead back to itself through the uses
/// of the local functions of the list; the local functions that lead to each other form its group.
/// </remarks>
internal sealed class LocalFunctionPlan
{
    private readonly bool[] _isFunction;
    private readonly int[][] _uses;
    private readonly int[][] _groups;
    private readonly bool[] _recursive;
    private readonly bool[] _declaredAhead;
    private readonly int[] _writePosition;

    private static readonly ConditionalWeakTable<SyntaxNode, PlanOfList> s_plans = new();

    private LocalFunctionPlan(bool[] isFunction, int[][] uses, int[][] groups, bool[] recursive, bool[] declaredAhead,
        int[] writePosition)
    {
        _isFunction = isFunction;
        _uses = uses;
        _groups = groups;
        _recursive = recursive;
        _declaredAhead = declaredAhead;
        _writePosition = writePosition;
    }

    // A plan, or none for a list without a local function, kept with the syntax node of its list
    private sealed record PlanOfList(LocalFunctionPlan? Plan);

    /// <summary>
    /// The plan of <paramref name="statements"/>, or <see langword="null"/> when it declares no local function.
    /// </summary>
    /// <param name="statements">The statement list.</param>
    /// <param name="model">The semantic model of the tree of the list.</param>
    public static LocalFunctionPlan? Create(IReadOnlyList<StatementSyntax> statements, SemanticModel model)
    {
        var count = statements.Count;
        var isFunction = new bool[count];
        var any = false;
        for (var i = 0; i < count; i++)
        {
            isFunction[i] = statements[i] is LocalFunctionStatementSyntax;
            any |= isFunction[i];
        }

        if (!any)
        {
            return null;
        }

        var uses = FindUses(statements, model);
        LocalFunctionWriteOrder.AddJumps(statements, isFunction, uses);
        var reach = FindReach(isFunction, uses);
        var groups = new int[count][];
        var recursive = new bool[count];
        // A group holds each statement at most once
        var group = new int[count];
        for (var i = 0; i < count; i++)
        {
            if (!isFunction[i])
            {
                groups[i] = [];
                continue;
            }

            recursive[i] = reach[i, i];
            var groupCount = 0;
            for (var j = 0; j < count; j++)
            {
                if (j == i || (isFunction[j] && reach[i, j] && reach[j, i]))
                {
                    group[groupCount++] = j;
                }
            }

            groups[i] = group.AsSpan(0, groupCount).ToArray();
        }

        var writePosition = LocalFunctionWriteOrder.FindPositions(isFunction, uses);
        var declaredAhead = FindDeclaredAhead(statements, isFunction, writePosition, model);
        return new LocalFunctionPlan(isFunction, uses, groups, recursive, declaredAhead, writePosition);
    }

    /// <summary>
    /// Whether the local that <paramref name="statement"/> declares is captured by a local function that is written in
    /// front of the statement (it is first used above it), so that the local is declared before that function and the
    /// declaration of the statement becomes an assignment (<see cref="JumpedOverDeclarations"/>).
    /// </summary>
    public static bool IsDeclaredAhead(StatementSyntax statement, SemanticModel model) =>
        TryFindPlan(statement, model, out _, out var index) is { } plan && plan._declaredAhead[index];

    /// <summary>
    /// Whether <paramref name="declaring"/>, one of the variables that <paramref name="statement"/> declares, is itself
    /// captured by a local function that is written in front of the statement. <see cref="IsDeclaredAhead"/> answers
    /// for all the variables of the statement together.
    /// </summary>
    /// <param name="statement">The statement that declares the variable.</param>
    /// <param name="declaring">The declarator or the designation of the variable.</param>
    /// <param name="name">The name of the variable.</param>
    /// <param name="model">The semantic model of the tree of the statement.</param>
    public static bool IsCapturedAhead(StatementSyntax statement, SyntaxNode declaring, string name,
        SemanticModel model)
    {
        if (TryFindPlan(statement, model, out var statements, out var index) is not { } plan)
        {
            return false;
        }

        for (var function = index + 1; function < statements.Count; function++)
        {
            if (plan._isFunction[function] && plan._writePosition[function] < index &&
                References(statements[function], declaring, name, model))
            {
                return true;
            }
        }

        return false;
    }

    // The plan of the list that holds the statement, under its labels, and the place of the statement in that list
    private static LocalFunctionPlan? TryFindPlan(StatementSyntax statement, SemanticModel model,
        out SyntaxList<StatementSyntax> statements, out int index)
    {
        statements = default;
        index = -1;
        while (statement.Parent is LabeledStatementSyntax labeled)
        {
            statement = labeled;
        }

        if (statement.Parent is not { } owner || owner is not (BlockSyntax or SwitchSectionSyntax))
        {
            return null;
        }

        statements = StatementsOf(owner);
        var holder = s_plans.GetValue(owner, node => new PlanOfList(Create(StatementsOf(node), model)));
        index = statements.IndexOf(statement);
        return index >= 0 ? holder.Plan : null;
    }

    private static SyntaxList<StatementSyntax> StatementsOf(SyntaxNode owner) =>
        owner is BlockSyntax block ? block.Statements : ((SwitchSectionSyntax)owner).Statements;

    /// <summary>Whether the statement at <paramref name="index"/> is a local function.</summary>
    public bool IsFunction(int index) => _isFunction[index];

    /// <summary>The indices of the local functions that the statement at <paramref name="index"/> uses.</summary>
    public IReadOnlyList<int> Uses(int index) => _uses[index];

    /// <summary>
    /// Whether <paramref name="node"/>, a part of a statement of the list, names <paramref name="function"/>, a local
    /// function of the list.
    /// </summary>
    public static bool IsUsedIn(SyntaxNode node, StatementSyntax function, SemanticModel model) =>
        function is LocalFunctionStatementSyntax { Identifier.ValueText: var name } &&
        node.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .OfType<IdentifierNameSyntax>()
            .Any((function, name, model), static (identifier, state) =>
                identifier.Identifier.ValueText == state.name && Names(state.function, identifier, state.model) &&
                !NeverRunCode.IsInLeftOut(identifier, state.model));

    /// <summary>
    /// The local function at <paramref name="index"/> and the ones that lead to each other with it, in order.
    /// </summary>
    public IReadOnlyList<int> Group(int index) => _groups[index];

    /// <summary>Whether the local function at <paramref name="index"/> reaches itself.</summary>
    public bool IsRecursive(int index) => _recursive[index];

    // The local declarations that a local function captures and that the function is written in front of: a function
    // is written where its first user is, and so are the functions that it uses. C# makes sure that every captured
    // local is declared and assigned before a use that can run, but not before one in unreachable code
    private static bool[] FindDeclaredAhead(IReadOnlyList<StatementSyntax> statements, bool[] isFunction,
        int[] position, SemanticModel model)
    {
        var count = statements.Count;
        var ahead = new bool[count];
        for (var function = 0; function < count; function++)
        {
            if (!isFunction[function])
            {
                continue;
            }

            for (var declaration = position[function] + 1; declaration < function; declaration++)
            {
                if (Captures(statements[function], statements[declaration], model))
                {
                    ahead[declaration] = true;
                }
            }
        }

        return ahead;
    }

    private static bool Captures(StatementSyntax function, StatementSyntax statement, SemanticModel model)
    {
        while (statement is LabeledStatementSyntax labeled)
        {
            statement = labeled.Statement;
        }

        if (statement is LocalDeclarationStatementSyntax { IsConst: false } declaration)
        {
            foreach (var declarator in declaration.Declaration.Variables)
            {
                if (References(function, declarator, declarator.Identifier.ValueText, model))
                {
                    return true;
                }
            }
        }

        foreach (var node in statement.DescendantNodes(static n => n is not (BlockSyntax or AnonymousFunctionExpressionSyntax)))
        {
            if (node is SingleVariableDesignationSyntax designation &&
                References(function, designation, designation.Identifier.ValueText, model))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool References(StatementSyntax function, SyntaxNode declaring, string name, SemanticModel model)
    {
        var identity = SwitchSectionLocals.LocalIdentity.Of(declaring, name, model);
        return function
            .DescendantNodes()
            .AsStackEnumerable()
            .Any((identity, model), static (node, state) =>
                state.identity.IsReferencedBy(node) && !NeverRunCode.IsInLeftOut(node, state.model));
    }

    private static int[][] FindUses(IReadOnlyList<StatementSyntax> statements, SemanticModel model)
    {
        var byName = new Dictionary<string, ImmutableArray<int>.Builder>();
        for (var i = 0; i < statements.Count; i++)
        {
            if (statements[i] is LocalFunctionStatementSyntax function)
            {
                var name = function.Identifier.ValueText;
                if (!byName.TryGetValue(name, out var indices))
                {
                    byName[name] = indices = ImmutableArray.CreateBuilder<int>();
                }

                indices.Add(i);
            }
        }

        var uses = new int[statements.Count][];
        // A statement uses each local function at most once
        var used = new int[statements.Count];
        for (var s = 0; s < statements.Count; s++)
        {
            var identifiers = statements[s]
                .DescendantNodesAndSelf()
                .AsStackEnumerable()
                .OfType<IdentifierNameSyntax>()
                .ToArray();
            var usedCount = 0;
            foreach (var identifier in identifiers)
            {
                if (!byName.TryGetValue(identifier.Identifier.ValueText, out var candidates))
                {
                    continue;
                }

                for (var c = 0; c < candidates.Count; c++)
                {
                    var function = candidates[c];
                    if (Array.IndexOf(used, function, 0, usedCount) < 0 &&
                        Names(statements[function], identifier, model) &&
                        !NeverRunCode.IsInLeftOut(identifier, model))
                    {
                        used[usedCount++] = function;
                    }
                }
            }

            Array.Sort(used, 0, usedCount);
            uses[s] = used.AsSpan(0, usedCount).ToArray();
        }

        return uses;
    }

    // The identifier names the local function: its region and, when the model binds it, its symbol
    private static bool Names(StatementSyntax function, IdentifierNameSyntax identifier, SemanticModel model)
    {
        var symbol = model.GetDeclaredSymbol<ISymbol>(function);
        return LoweringIdentity.GetRegion(identifier) == LoweringIdentity.GetRegion(function) &&
               (symbol == null || model.GetSymbol(identifier).IsEqualTo(symbol));
    }

    // reach[a, b]: the local function a uses b, directly or through other local functions
    private static bool[,] FindReach(bool[] isFunction, int[][] uses)
    {
        var count = isFunction.Length;
        var reach = new bool[count, count];
        for (var from = 0; from < count; from++)
        {
            if (!isFunction[from])
            {
                continue;
            }

            Stack<int> pending = new();
            pending.Push(from);
            while (pending.Count > 0)
            {
                foreach (var next in uses[pending.Pop()])
                {
                    if (isFunction[next] && !reach[from, next])
                    {
                        reach[from, next] = true;
                        pending.Push(next);
                    }
                }
            }
        }

        return reach;
    }
}
