namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;

/// <summary>
/// Writes through a <c>ref</c> local that is bound to an element of an array: <c>ref uint x = ref r[0]; x = 1u;</c>
/// writes <c>r[0]</c>. The local is a name for the element, so the write is reported at the element it is bound to,
/// when the local is written and every element it can be bound to belongs to a read-only array. A local that is only
/// read (<c>o[0] = x;</c>) is not a write, and one that may be bound to a writable array is not reported.
/// </summary>
/// <remarks>
/// A local is bound where it is initialized and where a <c>ref</c> is assigned to it. A <c>ref</c> local bound to
/// another <c>ref</c> local (<c>ref uint y = ref x;</c>) is bound to what that one is bound to. A <c>ref</c> returned
/// from a call, or any other binding, makes the local unknown, and an unknown local is never reported.
/// </remarks>
internal sealed class ElementRefLocals
{
    private readonly SemanticModel _model;
    private readonly Dictionary<ILocalSymbol, List<ExpressionSyntax>> _bindings = new(SymbolEqualityComparer.Default);
    private readonly List<ILocalSymbol> _order = new();
    private readonly HashSet<ILocalSymbol> _written = new(SymbolEqualityComparer.Default);

    private ElementRefLocals(SemanticModel model)
    {
        _model = model;
    }

    /// <summary>The writes through <c>ref</c> locals in <paramref name="body"/>, at the elements they are bound to.</summary>
    public static IEnumerable<ReadOnlyArrayWrite> Writes(SyntaxNode body, SemanticModel model, ReadOnlyArrayRoots roots)
    {
        var locals = new ElementRefLocals(model);
        foreach (var node in body.DescendantNodes())
        {
            locals.Read(node);
        }

        return locals.Report(roots);
    }

    private void Read(SyntaxNode node)
    {
        switch (node)
        {
            case VariableDeclaratorSyntax { Initializer.Value: RefExpressionSyntax reference } declarator when
                _model.GetDeclaredSymbol(declarator) is ILocalSymbol { RefKind: RefKind.Ref } local:
                Bind(local, reference.Expression);
                break;
            case AssignmentExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
                Right: RefExpressionSyntax rebound
            } reassignment when TrackedLocal(reassignment.Left) is { } target:
                Bind(target, rebound.Expression);
                break;
            case AssignmentExpressionSyntax assignment:
                Write(assignment.Left);
                break;
            case PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
            } prefixed:
                Write(prefixed.Operand);
                break;
            case PostfixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
            } postfixed:
                Write(postfixed.Operand);
                break;
            case ArgumentSyntax
            {
                RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword
            } argument when !RefForms.IsReadOnlyArgument(argument, _model):
                Write(argument.Expression);
                break;
        }
    }

    private ILocalSymbol? TrackedLocal(ExpressionSyntax expression) =>
        expression.UnwrapParentheses() is IdentifierNameSyntax &&
        _model.GetSymbol(expression) is ILocalSymbol { RefKind: RefKind.Ref } local
            ? local
            : null;

    private void Bind(ILocalSymbol local, ExpressionSyntax bound)
    {
        if (!_bindings.TryGetValue(local, out var list))
        {
            _bindings[local] = list = new List<ExpressionSyntax>();
            _order.Add(local);
        }

        list.Add(bound);
    }

    // x = 1u;  x++;  (x, y) = ...;  f(ref x);
    private void Write(ExpressionSyntax target)
    {
        target = target.UnwrapParentheses();
        if (target is TupleExpressionSyntax tuple)
        {
            foreach (var argument in tuple.Arguments)
            {
                Write(argument.Expression);
            }
        }
        else if (TrackedLocal(target) is { } local)
        {
            _written.Add(local);
        }
    }

    private IEnumerable<ReadOnlyArrayWrite> Report(ReadOnlyArrayRoots roots)
    {
        var reported = new HashSet<SyntaxNode>();
        foreach (var local in _order)
        {
            if (!_written.Contains(local) || !TryElementsOf(local, out var elements))
            {
                continue;
            }

            // Written through the local: every element it can name must belong to a read-only array
            var names = new List<string>();
            var allReadOnly = elements.Count > 0;
            foreach (var element in elements)
            {
                if (roots.RootOf(element.Expression) is { } root)
                {
                    names.Add(root.Name);
                }
                else
                {
                    allReadOnly = false;
                    break;
                }
            }

            if (!allReadOnly)
            {
                continue;
            }

            for (var i = 0; i < elements.Count; i++)
            {
                if (reported.Add(elements[i]))
                {
                    yield return new ReadOnlyArrayWrite(elements[i], names[i], ReadOnlyArrayWriteAnalysis.ElementReference);
                }
            }
        }
    }

    // The elements a ref local can be bound to, through ref locals bound to ref locals; false when one binding is
    // anything else
    private bool TryElementsOf(ILocalSymbol start, out List<ElementAccessExpressionSyntax> elements)
    {
        elements = new List<ElementAccessExpressionSyntax>();
        var visited = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        var pending = new Stack<ILocalSymbol>();
        pending.Push(start);
        while (pending.Count > 0)
        {
            var local = pending.Pop();
            if (!visited.Add(local))
            {
                continue;
            }

            if (!_bindings.TryGetValue(local, out var bound))
            {
                return false;
            }

            foreach (var expression in bound)
            {
                if (!TryAddTargets(expression, elements, pending))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // ref E[i] is an element; ref x is the ref local x; a conditional gives both branches
    private bool TryAddTargets(
        ExpressionSyntax expression,
        List<ElementAccessExpressionSyntax> elements,
        Stack<ILocalSymbol> pending)
    {
        expression = expression.UnwrapParentheses();
        switch (expression)
        {
            case ElementAccessExpressionSyntax element:
                elements.Add(element);
                return true;
            case ConditionalExpressionSyntax conditional:
                return TryAddBranch(conditional.WhenTrue, elements, pending) &&
                       TryAddBranch(conditional.WhenFalse, elements, pending);
            default:
                if (TrackedLocal(expression) is { } other)
                {
                    pending.Push(other);
                    return true;
                }

                return false;
        }
    }

    private bool TryAddBranch(
        ExpressionSyntax branch,
        List<ElementAccessExpressionSyntax> elements,
        Stack<ILocalSymbol> pending) =>
        branch.UnwrapParentheses() is RefExpressionSyntax reference &&
        TryAddTargets(reference.Expression, elements, pending);
}
