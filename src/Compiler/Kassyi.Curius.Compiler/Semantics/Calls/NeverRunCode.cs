using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The code that C# proves unreachable and that names a local function or a <c>using</c> variable before the variable
/// is assigned: an unreachable block, or an unreachable call of a local function that reads the variable. The C++
/// transpiler and the lowering (<c>RemovedCallEraser</c>) leave it out. The managed rewriter leaves out whole call
/// statements of a body that is not lowered; C# accepts the rest as it is.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] C# lets a local function that reads a variable be called before the variable is assigned only where the call
/// is unreachable (CS0165 otherwise). C++ and the lowered C# declare the variable at its initializer, so the function
/// cannot be declared before such a call. The call has no effect, so leaving it out keeps the meaning.
/// </para>
/// <para>
/// [WHY] Roslyn decides what is unreachable, never this class: <c>AnalyzeControlFlow</c> for a statement and
/// <see cref="ControlFlowGraph"/> for a call inside an expression. Any form that is not listed is not left out, and
/// CURI0003 reports it.
/// </para>
/// </remarks>
internal static class NeverRunCode
{
    private static readonly ConditionalWeakTable<Compilation, ConcurrentDictionary<SyntaxNode, HashSet<SyntaxNode>>>
        s_plans = new();

    private static readonly HashSet<SyntaxNode> s_none = [];

    /// <summary>
    /// Whether <paramref name="node"/>, a statement or a call of the tree of <paramref name="model"/> or a lowered copy
    /// of one, is left out.
    /// </summary>
    public static bool IsLeftOut(SyntaxNode node, SemanticModel model) =>
        node is InvocationExpressionSyntax { Expression: SimpleNameSyntax } or StatementSyntax &&
        model.TryGetOriginalNode(node, out var original, out var originalModel) &&
        original.RawKind == node.RawKind &&
        PlanOf(original, originalModel).Contains(original);

    /// <summary>Whether <paramref name="node"/> is inside a statement or a call that is left out.</summary>
    public static bool IsInLeftOut(SyntaxNode node, SemanticModel model)
    {
        if (!model.TryGetOriginalNode(node, out var original, out var originalModel) ||
            PlanOf(original, originalModel) is not { Count: > 0 } plan)
        {
            return false;
        }

        for (var current = original; current != null; current = current.Parent)
        {
            if (plan.Contains(current))
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<SyntaxNode> PlanOf(SyntaxNode node, SemanticModel model)
    {
        SyntaxNode? body = null;
        for (var current = node; current != null && body == null; current = current.Parent)
        {
            if (current is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax)
            {
                body = current;
            }
        }

        if (body == null)
        {
            return s_none;
        }

        var plans = s_plans.GetValue(model.Compilation,
            static _ => new ConcurrentDictionary<SyntaxNode, HashSet<SyntaxNode>>());
        return plans.TryGetValue(body, out var plan) ? plan : plans.GetOrAdd(body, Find(body, model));
    }

    private static HashSet<SyntaxNode> Find(SyntaxNode body, SemanticModel model)
    {
        var readers = FindReaders(body, model);
        if (readers.Count == 0)
        {
            return s_none;
        }

        var found = new HashSet<SyntaxNode>();
        HashSet<SyntaxNode>? unreachableCalls = null;
        foreach (var node in body.DescendantNodes())
        {
            if (node is not SimpleNameSyntax name || model.GetSymbol(name)?.OriginalDefinition is not { } symbol ||
                !readers.Contains(symbol))
            {
                continue;
            }

            if (FindUnreachableStatement(name, body, model) is { } statement)
            {
                found.Add(statement);
            }
            else if (name.Parent is InvocationExpressionSyntax call && call.Expression == name &&
                     symbol is IMethodSymbol { RefKind: RefKind.None, IsGenericMethod: false } &&
                     !HasLiveArgument(call) &&
                     (unreachableCalls ??= FindUnreachableCalls(body, model)).Contains(call))
            {
                found.Add(call);
            }
        }

        return found.Count == 0 ? s_none : found;
    }

    // The variables of the using declarations that a local function may read before they are assigned, and the local
    // functions that read one, directly or through another one. A body without such a variable keeps all its code
    private static HashSet<ISymbol> FindReaders(SyntaxNode body, SemanticModel model)
    {
        var found = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        ImmutableArray<(LocalFunctionStatementSyntax Syntax, ISymbol Symbol)>.Builder? functions = null;
        ImmutableArray<VariableDeclaratorSyntax>.Builder? resources = null;
        foreach (var node in body.DescendantNodes())
        {
            switch (node)
            {
                case LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 } declaration:
                    (resources ??= ImmutableArray.CreateBuilder<VariableDeclaratorSyntax>())
                        .AddRange(declaration.Declaration.Variables);
                    break;
                case LocalFunctionStatementSyntax function
                    when model.GetDeclaredSymbol<ISymbol>(function) is { } symbol:
                    functions ??= ImmutableArray.CreateBuilder<(LocalFunctionStatementSyntax Syntax, ISymbol Symbol)>();
                    functions.Add((function, symbol));
                    break;
            }
        }

        if (functions is null || resources is null)
        {
            return found;
        }

        for (var i = 0; i < resources.Count; i++)
        {
            var resource = resources[i];
            if (model.GetDeclaredSymbol<ISymbol>(resource) is not { } variable)
            {
                continue;
            }

            var readers = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { variable };
            int count;
            do
            {
                count = readers.Count;
                for (var j = 0; j < functions.Count; j++)
                {
                    var (syntax, symbol) = functions[j];
                    if (!readers.Contains(symbol) && Names(syntax, readers, model, syntax.Span.End))
                    {
                        readers.Add(symbol);
                    }
                }
            }
            while (readers.Count != count);

            // A name of a reader in the block of the declaration, up to the end of the initializer
            if (readers.Count > 1 && resource.FirstAncestorOrSelf<BlockSyntax>() is { } block &&
                Names(block, readers, model, resource.Span.End))
            {
                found.UnionWith(readers);
            }
        }

        return found;
    }

    private static bool Names(SyntaxNode node, HashSet<ISymbol> symbols, SemanticModel model, int end)
    {
        foreach (var descendant in node.DescendantNodes())
        {
            if (descendant is SimpleNameSyntax name && name.SpanStart < end &&
                model.GetSymbol(name)?.OriginalDefinition is { } symbol && symbols.Contains(symbol))
            {
                return true;
            }
        }

        return false;
    }

    // The outermost unreachable statement around the name whose scope is its own: a block, or the statement of an if,
    // an else or a loop. No jump enters one from outside, and no code outside names a variable that it declares
    private static StatementSyntax? FindUnreachableStatement(SyntaxNode name, SyntaxNode body, SemanticModel model)
    {
        StatementSyntax? found = null;
        for (var current = name; current != null && current != body; current = current.Parent)
        {
            if (current is StatementSyntax statement &&
                (statement is BlockSyntax { Parent: StatementSyntax or ElseClauseSyntax }
                     and not { Parent: LocalFunctionStatementSyntax or LabeledStatementSyntax } ||
                 statement.Parent is IfStatementSyntax or ElseClauseSyntax or WhileStatementSyntax
                     or ForStatementSyntax or ForEachStatementSyntax) &&
                model.AnalyzeControlFlow(statement) is { Succeeded: true, StartPointIsReachable: false })
            {
                found = statement;
            }
        }

        return found;
    }

    // An argument that the code after the call or the reachable code needs: a variable that it declares, or a throw
    // that runs and makes the call unreachable, as in F(true ? throw e : 1)
    private static bool HasLiveArgument(InvocationExpressionSyntax call)
    {
        foreach (var node in call.ArgumentList.DescendantNodes())
        {
            if (node is SingleVariableDesignationSyntax or ThrowExpressionSyntax)
            {
                return true;
            }
        }

        return false;
    }

    // The calls that only blocks of the flow graph hold that no path from the entry of their function reaches
    private static HashSet<SyntaxNode> FindUnreachableCalls(SyntaxNode body, SemanticModel model)
    {
        var unreachable = new HashSet<SyntaxNode>();
        if (!MethodFlowGraph.TryCreate(model, body, out var root))
        {
            return unreachable;
        }

        var reachable = new HashSet<SyntaxNode>();
        var pending = new Stack<ControlFlowGraph>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var graph = pending.Pop();
            foreach (var function in graph.LocalFunctions)
            {
                pending.Push(graph.GetLocalFunctionControlFlowGraph(function));
            }

            foreach (var block in graph.Blocks)
            {
                var calls = block.IsReachable ? reachable : unreachable;
                foreach (var operation in block.Operations)
                {
                    AddCalls(operation, graph, calls, pending);
                }

                if (block.BranchValue != null)
                {
                    AddCalls(block.BranchValue, graph, calls, pending);
                }
            }
        }

        unreachable.ExceptWith(reachable);
        return unreachable;
    }

    private static void AddCalls(IOperation operation, ControlFlowGraph graph, HashSet<SyntaxNode> calls,
        Stack<ControlFlowGraph> pending)
    {
        foreach (var descendant in operation.DescendantsAndSelf())
        {
            switch (descendant)
            {
                case IInvocationOperation:
                    calls.Add(descendant.Syntax);
                    break;
                case IFlowAnonymousFunctionOperation lambda:
                    pending.Push(graph.GetAnonymousFunctionControlFlowGraph(lambda));
                    break;
            }
        }
    }
}
