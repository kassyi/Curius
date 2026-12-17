namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;

/// <summary>
/// What each variable that can hold an array (<see cref="AliasKey"/>) is given in a method body. The readable values
/// are its initializer, the right side of each simple assignment or tuple-literal deconstruction, the members of an
/// object initializer, and the fields of a struct of the same type that is copied into it. A variable or struct that is
/// also given a value whose content is not read (an array element, a call, a property, a compound assignment, a
/// <c>ref</c> or <c>out</c> argument, a mutable <c>ref</c> or an address) holds what its declaration says on top of
/// those. A struct reset to its default value gives its fields <see langword="null"/>, which is neither.
/// </summary>
internal sealed class AliasSources
{
    private readonly SemanticModel _model;
    private readonly Dictionary<AliasKey, ImmutableArray<AliasSource>.Builder> _sources = new();

    // The keys in the order their first source was recorded, so that the solver visits them in source order
    private readonly List<AliasKey> _keyOrder = new();

    // The variables and structs given a value whose content is not read
    private readonly HashSet<AliasKey> _unread = new();

    // A ref local that is bound once to a variable and never rebound stands for that variable
    private readonly Dictionary<ILocalSymbol, AliasKey> _refAliases = new(SymbolEqualityComparer.Default);

    private AliasSources(SemanticModel model)
    {
        _model = model;
    }

    internal SemanticModel Model => _model;

    /// <summary>The readable sources recorded for each variable.</summary>
    public Dictionary<AliasKey, ImmutableArray<AliasSource>> Entries { get; } = new();

    /// <summary>The variables that have sources, in the order of their first source.</summary>
    public IReadOnlyList<AliasKey> OrderedKeys => _keyOrder;

    /// <summary>Reads the sources of every variable of <paramref name="body"/>.</summary>
    public static AliasSources Collect(SyntaxNode body, SemanticModel model)
    {
        var collector = new AliasSources(model);
        collector.FindRefAliases(body);
        foreach (var node in body.DescendantNodes())
        {
            collector.Visit(node);
        }

        foreach (var pair in collector._sources)
        {
            collector.Entries[pair.Key] = pair.Value.ToImmutable();
        }

        return collector;
    }

    /// <summary>
    /// Whether <paramref name="key"/>, or a struct that holds it, was given a value whose content is not read.
    /// </summary>
    public bool HoldsUnreadValue(AliasKey key)
    {
        for (var length = 0; length <= key.Path.Length; length++)
        {
            if (_unread.Contains(key.Prefix(length)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The key of <paramref name="expression"/>, with a ref local that is bound once and never rebound replaced by the
    /// variable it is bound to (<c>ref var d = ref a;</c> makes <c>d</c> and <c>d.Data</c> the same keys as <c>a</c> and
    /// <c>a.Data</c>); <see langword="null"/> when it has none.
    /// </summary>
    public AliasKey? KeyOf(ExpressionSyntax expression) =>
        AliasKey.Of(expression, _model) is { } key &&
        key.Variable is ILocalSymbol { IsRef: true } local &&
        _refAliases.TryGetValue(local, out var target)
            ? target.Concat(key.Path)
            : AliasKey.Of(expression, _model);

    // A ref local initialized with ref <variable> and never assigned another ref is the variable for its whole life;
    // the locals are visited in declaration order, so the variable of a ref local that is itself an alias is known
    private void FindRefAliases(SyntaxNode body)
    {
        var rebound = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        foreach (var node in body.DescendantNodes())
        {
            if (node is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Right: RefExpressionSyntax } reassignment &&
                _model.GetSymbol(reassignment.Left) is ILocalSymbol { IsRef: true } local)
            {
                rebound.Add(local);
            }
        }

        foreach (var node in body.DescendantNodes())
        {
            if (node is VariableDeclaratorSyntax { Initializer.Value: RefExpressionSyntax reference } declarator &&
                _model.GetDeclaredSymbol(declarator) is ILocalSymbol { IsRef: true } local &&
                !rebound.Contains(local) &&
                KeyOf(reference.Expression) is { } target)
            {
                _refAliases[local] = target;
            }
        }
    }

    // The initializer of a ref local that stands for a variable: it binds, it does not hand the variable out
    private bool IsAliasInitializer(RefExpressionSyntax reference) =>
        reference.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } &&
        _model.GetDeclaredSymbol(declarator) is ILocalSymbol local &&
        _refAliases.ContainsKey(local);

    internal void Add(AliasKey key, AliasSource source)
    {
        if (!_sources.TryGetValue(key, out var list))
        {
            _sources[key] = list = ImmutableArray.CreateBuilder<AliasSource>();
            _keyOrder.Add(key);
        }

        list.Add(source);
    }

    // x = <value>;  w.Inner.Data = <value>;  var w = new S { Data = <value> };  w = other;
    internal void AddValue(AliasKey key, ExpressionSyntax value)
    {
        if (IsArrayLike(key.Last))
        {
            // x = x gives x nothing new; recorded, it would be a cycle that ReadOnlyArrayRoots takes as read-only
            if (KeyOf(value) is not { } sourceArrayKey || !key.Equals(sourceArrayKey))
            {
                Add(key, AliasSource.FromExpression(value));
            }

            return;
        }

        if (!IsStruct(key.Last))
        {
            return;
        }

        value = value.UnwrapParentheses();
        if (ObjectInitializerOf(value) is { } initializer)
        {
            AddObjectInitializer(key, initializer, !IsDefaultStructConstruction(value));
            return;
        }

        if (value is WithExpressionSyntax with)
        {
            AddWith(key, with, excluded: null);
            return;
        }

        if (AliasStructCopySources.TryAdd(this, key, value) || IsDefaultStructValue(value))
        {
            return;
        }

        _unread.Add(key);
    }

    internal void MarkUnread(AliasKey key) => _unread.Add(key);

    private static InitializerExpressionSyntax? ObjectInitializerOf(ExpressionSyntax value) =>
        value.UnwrapParentheses() is BaseObjectCreationExpressionSyntax
        {
            Initializer: { RawKind: (int)SyntaxKind.ObjectInitializerExpression } initializer
        }
            ? initializer
            : null;

    private static bool IsArrayLike(ISymbol symbol) =>
        AliasStructCopySources.TypeOf(symbol) is { } type && type.TryGetArrayLikeElementType(out _);

    private static bool IsStruct(ISymbol symbol) =>
        AliasStructCopySources.TypeOf(symbol) is { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None };

    private void Visit(SyntaxNode node)
    {
        switch (node)
        {
            case VariableDeclaratorSyntax { Initializer.Value: { } value } declarator:
                AddInitializer(declarator, value);
                break;
            case AssignmentExpressionSyntax assignment:
                AddAssignment(assignment);
                break;
            case ArgumentSyntax
            {
                RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword
            } argument when !RefForms.IsReadOnlyArgument(argument, _model):
                AliasDeconstructionSources.MarkTargetUnread(this, argument.Expression);
                break;
            case RefExpressionSyntax reference when !RefForms.IsReadOnly(reference, _model) &&
                                                    !IsAliasInitializer(reference):
                AliasDeconstructionSources.MarkTargetUnread(this, reference.Expression);
                break;
            case PrefixUnaryExpressionSyntax addressOf when addressOf.IsKind(SyntaxKind.AddressOfExpression):
                AliasDeconstructionSources.MarkTargetUnread(this, addressOf.Operand);
                break;
            case ForEachStatementSyntax loop when _model.GetDeclaredSymbol(loop) is ILocalSymbol iteration:
                MarkUnread(AliasKey.ForVariable(iteration));
                break;
            case ForEachVariableStatementSyntax loop:
                MarkDesignationsUnread(loop.Variable);
                break;
            case SingleVariableDesignationSyntax designation when
                designation.FirstAncestorOrSelf<SyntaxNode>(static n => n is PatternSyntax or DeclarationExpressionSyntax)
                    is PatternSyntax:
                MarkDesignationsUnread(designation);
                break;
        }
    }

    // A variable that a foreach loop or a pattern declares is given its value where nothing is read: the elements of
    // the loop, the matched value
    private void MarkDesignationsUnread(SyntaxNode declaration)
    {
        foreach (var node in declaration.DescendantNodesAndSelf())
        {
            if (node is SingleVariableDesignationSyntax single &&
                _model.GetDeclaredSymbol(single) is ILocalSymbol local)
            {
                MarkUnread(AliasKey.ForVariable(local));
            }
        }
    }

    private void AddInitializer(VariableDeclaratorSyntax declarator, ExpressionSyntax value)
    {
        if (_model.GetDeclaredSymbol(declarator) is ILocalSymbol local && !_refAliases.ContainsKey(local))
        {
            AddValue(AliasKey.ForVariable(local), value);
        }
    }

    // x = <value>;  x += ...;  (a, b) = ...;
    private void AddAssignment(AssignmentExpressionSyntax assignment)
    {
        if (assignment.Parent is InitializerExpressionSyntax)
        {
            return;
        }

        if (assignment.Left is TupleExpressionSyntax or DeclarationExpressionSyntax)
        {
            AliasDeconstructionSources.AddDeconstruction(this, assignment.Left, assignment.Right);
            return;
        }

        if (KeyOf(assignment.Left) is not { } key)
        {
            return;
        }

        if (assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
        {
            AddValue(key, assignment.Right);
        }
        else
        {
            MarkUnread(key);
        }
    }

    private bool IsDefaultStructConstruction(ExpressionSyntax value) =>
        value.UnwrapParentheses() is BaseObjectCreationExpressionSyntax creation &&
        (creation.ArgumentList is null || creation.ArgumentList.Arguments.Count == 0) &&
        _model.GetSymbol(creation) is IMethodSymbol
        {
            IsImplicitlyDeclared: true,
            ContainingType.IsValueType: true
        };

    private bool IsDefaultStructValue(ExpressionSyntax value)
    {
        value = value.UnwrapParentheses();
        return value switch
        {
            DefaultExpressionSyntax => true,
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.DefaultLiteralExpression) => true,
            BaseObjectCreationExpressionSyntax { Initializer: null } creation => IsDefaultStructConstruction(creation),
            _ => false
        };
    }

    // new S(...) { A = x, Inner = { B = y } }: the named fields get their values; with a constructor other than the
    // implicit one, the fields the initializer does not name hold what the constructor gave them
    private void AddObjectInitializer(AliasKey prefix, InitializerExpressionSyntax initializer, bool unnamedUnread)
    {
        var named = AddNamedMembers(prefix, initializer, excluded: null, unnamedUnread);
        if (unnamedUnread && AliasStructCopySources.TypeOf(prefix.Last) is { } type)
        {
            MarkUnnamedFieldsUnread(prefix, type, named);
        }
    }

    // The members an initializer names get their values, except those in excluded (a field that a later with expression
    // names again); returns the fields it names
    private HashSet<IFieldSymbol>? AddNamedMembers(
        AliasKey prefix,
        InitializerExpressionSyntax initializer,
        HashSet<IFieldSymbol>? excluded,
        bool nestedUnnamedUnread)
    {
        HashSet<IFieldSymbol>? named = null;
        foreach (var member in initializer.Expressions)
        {
            if (member is not AssignmentExpressionSyntax { Left: IdentifierNameSyntax name } assigned ||
                _model.GetSymbol(name) is not IFieldSymbol { IsStatic: false } field)
            {
                continue;
            }

            (named ??= new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default)).Add(field);
            if (excluded is not null && excluded.Contains(field))
            {
                continue;
            }

            var memberKey = prefix.Append(field);
            if (assigned.Right.UnwrapParentheses() is InitializerExpressionSyntax nested &&
                nested.IsKind(SyntaxKind.ObjectInitializerExpression))
            {
                AddObjectInitializer(memberKey, nested, nestedUnnamedUnread);
            }
            else
            {
                AddValue(memberKey, assigned.Right);
            }
        }

        return named;
    }

    // h with { Fixed = o }: the named fields get their values; the other fields are the receiver's. A receiver that
    // is a variable of the same struct type is copied into the key without the named fields, a default value gives
    // them nothing, and any other receiver (a call, an element) gives them a value whose content is not read
    private void AddWith(AliasKey key, WithExpressionSyntax with, HashSet<IFieldSymbol>? excluded)
    {
        var named = with.Initializer is { } initializer ? AddNamedMembers(key, initializer, excluded, nestedUnnamedUnread: true) : null;
        if (excluded is not null)
        {
            if (named is null)
            {
                named = excluded;
            }
            else
            {
                named.UnionWith(excluded);
            }
        }

        var receiver = with.Expression.UnwrapParentheses();
        if (receiver is WithExpressionSyntax inner)
        {
            AddWith(key, inner, named);
        }
        else if (IsDefaultStructValue(receiver))
        {
            return;
        }
        else if (AliasStructCopySources.TryAdd(this, key, receiver, named))
        {
            return;
        }
        else if (AliasStructCopySources.TypeOf(key.Last) is { } type)
        {
            MarkUnnamedFieldsUnread(key, type, named);
        }
    }

    private void MarkUnnamedFieldsUnread(AliasKey prefix, ITypeSymbol type, HashSet<IFieldSymbol>? named)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false, IsImplicitlyDeclared: false } field &&
                (named is null || !named.Contains(field)))
            {
                _unread.Add(prefix.Append(field));
            }
        }
    }
}
