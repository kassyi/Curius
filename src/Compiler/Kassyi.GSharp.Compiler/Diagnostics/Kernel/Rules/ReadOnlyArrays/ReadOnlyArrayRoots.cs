namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;

/// <summary>
/// Which expressions hold a <c>[GpuReadOnly]</c> array: the array itself (a parameter, a field or a property with the
/// attribute, or the parameter of a callee that is being checked), and what is computed from it without leaving the
/// array: a conversion, <c>Gpu.NotNull</c>, a slice or <c>AsSpan()</c>, a <c>new Span&lt;T&gt;(array)</c>, a
/// conditional of such values, and a variable (a local, a parameter or a field of a struct local) that is given nothing
/// else. <see langword="null"/> holds no array, so a variable given <see langword="null"/> and read-only arrays holds
/// only read-only arrays.
/// </summary>
/// <remarks>
/// Every expression is read once into its leaves: a read-only array, <see langword="null"/>, something else, or a
/// variable. The variables form a graph (a variable depends on the variables its sources are made of), and
/// <see cref="Solve"/> walks it once: a variable that depends on something else, directly or through other variables,
/// holds something else, and each of the other variables is read-only when a read-only array reaches it. The work is
/// linear in the number of sources and edges, so a long chain of conditionals between variables costs no more than a
/// chain of copies.
/// </remarks>
/// <param name="model">The semantic model of the body.</param>
/// <param name="checkedParameter">
/// The parameter of the callee that is being checked, taken as a read-only array whatever its attributes are, or
/// <see langword="null"/> for the method that is analysed.
/// </param>
/// <param name="followsAttributes">
/// Whether a <c>[GpuReadOnly]</c> parameter, field or property is a read-only array. A callee is checked for the one
/// parameter, since a write to another <c>[GpuReadOnly]</c> parameter is reported where it is written.
/// </param>
/// <param name="sources">What each variable of the body is given (<see cref="AliasSources"/>).</param>
internal sealed class ReadOnlyArrayRoots(
    SemanticModel model,
    IParameterSymbol? checkedParameter,
    bool followsAttributes,
    AliasSources sources)
{
    // A syntax tree deeper than this is not followed; what is below counts as something else (never a report)
    private const int MaxSyntaxDepth = 512;

    private enum LeafKind
    {
        // A read-only array
        ReadOnly,

        // No array: null, default
        Null,

        // Anything else, or what cannot be told
        Other,

        // Whatever a variable holds
        Variable
    }

    private readonly record struct Leaf(LeafKind Kind, ISymbol? Symbol, AliasKey Key);

    private readonly Dictionary<AliasKey, int> _nodeOf = new();
    private readonly List<AliasKey> _keys = new();
    private readonly List<List<Leaf>> _leaves = new();
    private bool[] _holdsOther = [];
    private ISymbol?[] _root = [];

    /// <summary>
    /// Solves what each variable holds; call once before <see cref="RootOf(ExpressionSyntax)"/>.
    /// </summary>
    public void Solve()
    {
        // Nodes are the variables with sources, and the variables the sources are made of
        foreach (var key in sources.OrderedKeys)
        {
            NodeOf(key);
        }

        // NodeOf adds a node, and the loop reads the sources of each node once, in the order the nodes were added
        for (var node = 0; node < _keys.Count; node++)
        {
            FillLeaves(node);
        }

        var count = _keys.Count;
        var dependents = new List<int>[count];
        _holdsOther = new bool[count];
        _root = new ISymbol?[count];
        var pending = new Queue<int>();
        for (var node = 0; node < count; node++)
        {
            foreach (var leaf in _leaves[node])
            {
                if (leaf.Kind == LeafKind.Other)
                {
                    if (!_holdsOther[node])
                    {
                        _holdsOther[node] = true;
                        pending.Enqueue(node);
                    }
                }
                else if (leaf.Kind == LeafKind.Variable)
                {
                    (dependents[_nodeOf[leaf.Key]] ??= new List<int>()).Add(node);
                }
            }
        }

        // The variables that something else reaches: each is marked once and its dependents are looked at once
        while (pending.Count > 0)
        {
            var node = pending.Dequeue();
            if (dependents[node] is not { } list)
            {
                continue;
            }

            foreach (var dependent in list)
            {
                if (!_holdsOther[dependent])
                {
                    _holdsOther[dependent] = true;
                    pending.Enqueue(dependent);
                }
            }
        }

        // The array that a variable that holds no other array stands for: its own read-only leaf first, then the one
        // of a variable it depends on
        for (var node = 0; node < count; node++)
        {
            if (_holdsOther[node])
            {
                continue;
            }

            foreach (var leaf in _leaves[node])
            {
                if (leaf.Kind == LeafKind.ReadOnly)
                {
                    _root[node] = leaf.Symbol;
                    pending.Enqueue(node);
                    break;
                }
            }
        }

        while (pending.Count > 0)
        {
            var node = pending.Dequeue();
            if (dependents[node] is not { } list)
            {
                continue;
            }

            foreach (var dependent in list)
            {
                if (!_holdsOther[dependent] && _root[dependent] is null)
                {
                    _root[dependent] = _root[node];
                    pending.Enqueue(dependent);
                }
            }
        }
    }

    /// <summary>
    /// The read-only array that <paramref name="expression"/> holds, or <see langword="null"/> when it holds anything
    /// else, no array at all, or when that cannot be told.
    /// </summary>
    public ISymbol? RootOf(ExpressionSyntax expression)
    {
        var leaves = new List<Leaf>();
        Flatten(expression, leaves, 0);
        ISymbol? root = null;
        foreach (var leaf in leaves)
        {
            switch (leaf.Kind)
            {
                case LeafKind.Other:
                    return null;
                case LeafKind.ReadOnly:
                    root ??= leaf.Symbol;
                    break;
                case LeafKind.Variable when _nodeOf.TryGetValue(leaf.Key, out var node):
                    if (_holdsOther[node])
                    {
                        return null;
                    }

                    root ??= _root[node];
                    break;
                case LeafKind.Variable:
                    // A variable without sources: its declaration when it holds an unread value; else it is given
                    // its value where nothing is read (a foreach or pattern variable, a field of one), which is
                    // something else
                    if (!HoldsUnreadValue(leaf.Key) || RootOfSymbol(leaf.Key.Last) is not { } declared)
                    {
                        return null;
                    }

                    root ??= declared;
                    break;
            }
        }

        return root;
    }

    /// <summary>
    /// The receiver of a call written <c>x.M(...)</c> when <paramref name="method"/> is an instance or extension
    /// method, else its first argument (<c>Array.Fill(x, ...)</c>, <c>MemoryExtensions.AsSpan(x)</c>).
    /// </summary>
    private static ExpressionSyntax? ReceiverOrFirstArgument(
        InvocationExpressionSyntax invocation,
        IMethodSymbol method) =>
        invocation.Expression is MemberAccessExpressionSyntax access && (!method.IsStatic || method.ReducedFrom != null)
            ? access.Expression
            : invocation.ArgumentList.Arguments.Count > 0
                ? invocation.ArgumentList.Arguments[0].Expression
                : null;

    private int NodeOf(AliasKey key)
    {
        if (_nodeOf.TryGetValue(key, out var node))
        {
            return node;
        }

        node = _keys.Count;
        _nodeOf[key] = node;
        _keys.Add(key);
        _leaves.Add(new List<Leaf>());
        return node;
    }

    // What a variable is given: the declaration when it holds an unread value, then the sources in source order
    private void FillLeaves(int node)
    {
        var key = _keys[node];
        var leaves = _leaves[node];
        var hasSources = sources.Entries.TryGetValue(key, out var given);
        if (HoldsUnreadValue(key))
        {
            leaves.Add(
                RootOfSymbol(key.Last) is { } declared
                    ? new Leaf(LeafKind.ReadOnly, declared, default)
                    : new Leaf(LeafKind.Other, null, default));
        }
        else if (!hasSources)
        {
            // Given its value where nothing is read (a foreach or pattern variable, a field of one)
            leaves.Add(new Leaf(LeafKind.Other, null, default));
        }

        if (!hasSources)
        {
            return;
        }

        foreach (var source in given)
        {
            if (source.Expression is { } expression)
            {
                var start = leaves.Count;
                Flatten(expression, leaves, 0);
                for (var i = start; i < leaves.Count; i++)
                {
                    if (leaves[i].Kind == LeafKind.Variable)
                    {
                        NodeOf(leaves[i].Key);
                    }
                }
            }
            else if (source.Key is { } copied)
            {
                NodeOf(copied);
                leaves.Add(new Leaf(LeafKind.Variable, null, copied));
            }
        }
    }

    // The leaves of an expression that holds an array: the values it can be, and the variables it can be read from
    private void Flatten(ExpressionSyntax expression, List<Leaf> leaves, int depth)
    {
        if (depth > MaxSyntaxDepth)
        {
            leaves.Add(new Leaf(LeafKind.Other, null, default));
            return;
        }

        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                Flatten(parenthesized.Expression, leaves, depth + 1);
                break;
            case CastExpressionSyntax cast:
                Flatten(cast.Expression, leaves, depth + 1);
                break;
            case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } bang:
                Flatten(bang.Operand, leaves, depth + 1);
                break;
            case RefExpressionSyntax reference:
                Flatten(reference.Expression, leaves, depth + 1);
                break;
            case ConditionalExpressionSyntax conditional:
                Flatten(conditional.WhenTrue, leaves, depth + 1);
                Flatten(conditional.WhenFalse, leaves, depth + 1);
                break;
            case LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression or (int)SyntaxKind.DefaultLiteralExpression }:
            case DefaultExpressionSyntax:
                leaves.Add(new Leaf(LeafKind.Null, null, default));
                break;
            case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                FlattenVariable(expression, leaves, depth);
                break;
            case InvocationExpressionSyntax invocation:
                FlattenCall(invocation, leaves, depth);
                break;
            case ObjectCreationExpressionSyntax { ArgumentList.Arguments: [{ } only] } creation when
                model.GetTypeInfo(creation).Type.TryGetArrayLikeElementType(out _):
                Flatten(only.Expression, leaves, depth + 1);
                break;
            default:
                leaves.Add(new Leaf(LeafKind.Other, null, default));
                break;
        }
    }

    // A variable is read as itself; a parameter, a field or a property that is not a variable (a field of a call
    // result, this.Field) is what its declaration says
    private void FlattenVariable(ExpressionSyntax expression, List<Leaf> leaves, int depth)
    {
        if (sources.KeyOf(expression) is { } key)
        {
            leaves.Add(new Leaf(LeafKind.Variable, null, key));
            return;
        }

        // (h with { Fixed = o }).Fixed has the value the with expression gives the field, and the receiver's otherwise
        if (expression is MemberAccessExpressionSyntax { Expression: var receiver } access &&
            model.GetSymbol(access) is IFieldSymbol { IsStatic: false } field &&
            FlattenWithMember(receiver, field, leaves, depth))
        {
            return;
        }

        leaves.Add(
            RootOfSymbol(model.GetSymbol(expression)) is { } declared
                ? new Leaf(LeafKind.ReadOnly, declared, default)
                : new Leaf(LeafKind.Other, null, default));
    }

    private bool FlattenWithMember(ExpressionSyntax receiver, IFieldSymbol field, List<Leaf> leaves, int depth)
    {
        if (depth > MaxSyntaxDepth || receiver.UnwrapParentheses() is not WithExpressionSyntax with)
        {
            return false;
        }

        if (with.Initializer is { } initializer)
        {
            foreach (var member in initializer.Expressions)
            {
                if (member is AssignmentExpressionSyntax { Left: IdentifierNameSyntax name } assigned &&
                    SymbolEqualityComparer.Default.Equals(model.GetSymbol(name), field))
                {
                    Flatten(assigned.Right, leaves, depth + 1);
                    return true;
                }
            }
        }

        // An unnamed field is the receiver's: a variable of the same struct, or the declaration of the field
        if (FlattenWithMember(with.Expression, field, leaves, depth + 1))
        {
            return true;
        }

        if (sources.KeyOf(with.Expression) is { } receiverKey)
        {
            leaves.Add(new Leaf(LeafKind.Variable, null, receiverKey.Append(field)));
            return true;
        }

        return false;
    }

    private bool HoldsUnreadValue(AliasKey key) =>
        key.Variable is IParameterSymbol || sources.HoldsUnreadValue(key);

    private ISymbol? RootOfSymbol(ISymbol? symbol)
    {
        switch (symbol)
        {
            case IParameterSymbol parameter when SymbolEqualityComparer.Default.Equals(parameter, checkedParameter):
                return parameter;
            case IParameterSymbol parameter when IsReadOnlyArray(parameter, parameter.Type):
                return parameter;
            case IFieldSymbol { IsStatic: false } field when IsReadOnlyArray(field, field.Type):
                return field;
            case IPropertySymbol { IsStatic: false } property when IsReadOnlyArray(property, property.Type):
                return property;
            default:
                return null;
        }
    }

    private bool IsReadOnlyArray(ISymbol symbol, ITypeSymbol type) =>
        followsAttributes && symbol.HasAttribute(KnownAttributes.GpuReadOnly) && type.TryGetArrayLikeElementType(out _);

    private void FlattenCall(InvocationExpressionSyntax invocation, List<Leaf> leaves, int depth)
    {
        if (model.GetSymbol(invocation) is not IMethodSymbol method)
        {
            leaves.Add(new Leaf(LeafKind.Other, null, default));
            return;
        }

        // Gpu.NotNull(array) returns its argument
        if (GpuMacroClassifier.Classify(method).Kind == GpuMacroKind.NotNull &&
            invocation.ArgumentList.Arguments.Count == 1)
        {
            Flatten(invocation.ArgumentList.Arguments[0].Expression, leaves, depth + 1);
            return;
        }

        // A slice or AsSpan() views the same elements
        if (SpanWriteClassifier.IsPureViewMethod(method) && ReceiverOrFirstArgument(invocation, method) is { } operand)
        {
            Flatten(operand, leaves, depth + 1);
            return;
        }

        leaves.Add(new Leaf(LeafKind.Other, null, default));
    }
}
