using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The parts of the tracked parameters that a lowered body names (<c>c</c>, <c>c.X</c>, <c>c.P.X</c>), each with keys
/// for <see cref="ParameterStateFlow"/>, so that a change of one field is not a change of another one.
/// </summary>
/// <remarks>
/// A part is followed through instance fields and auto-properties, up to a <c>ref</c> field (what lies behind it is not
/// part of the parameter) and to a struct with an explicit layout (its fields may overlap). A part has its own key,
/// which stands for the fields that the body does not name, followed by the keys of the parts in it: a use of the part
/// is a use of all of them. A member called on a part uses the parts that its body names (<see cref="ReceiverParts"/>).
/// </remarks>
internal sealed class ParameterParts
{
    private readonly ImmutableArray<IParameterSymbol> _parameters;
    private readonly ParameterPart[] _roots;
    private readonly SemanticModel _semanticModel;

    // By the name of the parameter in a call of a member on it (c.Next(), c.P.Sum)
    private readonly Dictionary<IdentifierNameSyntax, MemberUse> _memberUses = [];

    /// <summary>Collects the parts that <paramref name="body"/> names.</summary>
    /// <param name="parameters">The parameters to follow.</param>
    /// <param name="kept">The parameters of which the frame keeps parts.</param>
    /// <param name="body">The state switch of the lowered state machine.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares the parameters.</param>
    public ParameterParts(
        ImmutableArray<IParameterSymbol> parameters, ImmutableArray<KeptParameter> kept, SwitchStatementSyntax body,
        SemanticModel semanticModel)
    {
        _parameters = parameters;
        _semanticModel = semanticModel;
        _roots = new ParameterPart[parameters.Length];
        for (var i = 0; i < _roots.Length; i++)
        {
            _roots[i] = new ParameterPart(parameters[i].Name, parameters[i].RefKind != RefKind.None);
        }

        foreach (var node in body.DescendantNodes())
        {
            if (node is IdentifierNameSyntax name)
            {
                Find(name, out _);
            }
        }

        // [WHY] After the names: a ref field that the body names keeps being one
        foreach (var node in body.DescendantNodes())
        {
            if (node is IdentifierNameSyntax name)
            {
                AddMemberUse(name);
            }
        }

        // Each kept part gets keys of its own, so that the key of the part around it stands for what is not kept
        foreach (var parameter in kept)
        {
            KeepParts(parameter);
        }

        foreach (var root in _roots)
        {
            KeyCount = root.Number(KeyCount);
        }
    }

    /// <summary>The number of keys of all the parts.</summary>
    public int KeyCount { get; }

    /// <summary>The part that stands for the parameter at <paramref name="index"/> as a whole.</summary>
    public ParameterPart this[int index] => _roots[index];

    /// <summary>
    /// The largest part that the use <paramref name="name"/> of a parameter reaches by member accesses, or
    /// <see langword="null"/> when it names no tracked parameter.
    /// </summary>
    /// <param name="name">The name to look at.</param>
    /// <param name="expression">The expression that names the part, without parentheses around it.</param>
    public ParameterPart? Find(IdentifierNameSyntax name, out ExpressionSyntax expression)
    {
        expression = name;
        if (FindRoot(name) is not { } part)
        {
            return null;
        }

        while (!part.IsReference && FindMember(expression, out var access) is { } member)
        {
            part = part.GetOrAdd(member.Name, isReference: member is IFieldSymbol { RefKind: not RefKind.None });
            expression = access;
        }

        return part;
    }

    /// <summary>
    /// The parts that the member called on the parameter at <paramref name="name"/> (<c>c.Next()</c>) reads and
    /// changes; <see langword="false"/> when no member runs there.
    /// </summary>
    public bool TryGetMemberUse(IdentifierNameSyntax name, out MemberUse use) => _memberUses.TryGetValue(name, out use);

    private void AddMemberUse(IdentifierNameSyntax name)
    {
        if (Find(name, out var expression) is { IsReference: false } part &&
            _semanticModel.GetSafeOperation(expression) is { } receiver &&
            ReceiverParts.OfCallOn(receiver, _semanticModel.Compilation) is { } parts)
        {
            _memberUses.Add(name, new MemberUse(GetParts(part, parts.Reads), GetParts(part, parts.Changes)));
        }
    }

    private void KeepParts(KeptParameter kept)
    {
        for (var i = 0; i < _roots.Length; i++)
        {
            if (_parameters[i].Ordinal != kept.Parameter.Ordinal)
            {
                continue;
            }

            foreach (var path in kept.Values)
            {
                var part = _roots[i];
                foreach (var member in path)
                {
                    part = part.GetOrAdd(member.Name, isReference: false);
                }

                part.Keep();
            }
        }
    }

    private static ImmutableArray<ParameterPart> GetParts(
        ParameterPart root, ImmutableArray<ImmutableArray<string>> paths)
    {
        var parts = ImmutableArray.CreateBuilder<ParameterPart>(paths.Length);
        foreach (var path in paths)
        {
            var part = root;
            foreach (var member in path)
            {
                part = part.GetOrAdd(member, isReference: false);
            }

            parts.Add(part);
        }

        return parts.ToImmutable();
    }

    /// <summary>The part that <paramref name="target"/> is, or <see langword="null"/>.</summary>
    public ParameterPart? FindTarget(ExpressionSyntax target)
    {
        var whole = target.UnwrapParentheses();
        var root = whole;
        while (root is MemberAccessExpressionSyntax access && access.IsKind(SyntaxKind.SimpleMemberAccessExpression))
        {
            root = access.Expression.UnwrapParentheses();
        }

        return root is IdentifierNameSyntax name && Find(name, out var expression) is { } part && expression == whole
            ? part
            : null;
    }

    // A name that lowering made and that has no symbol counts as the parameter of the same name
    private ParameterPart? FindRoot(IdentifierNameSyntax name)
    {
        if (name.Parent is MemberAccessExpressionSyntax access && access.Name == name)
        {
            return null;
        }

        for (var i = 0; i < _roots.Length; i++)
        {
            if (_parameters[i].Name == name.Identifier.ValueText)
            {
                var symbol = LoweringIdentity.ForReference(name, _semanticModel).Symbol;
                return symbol is null || symbol.IsEqualTo(_parameters[i].OriginalDefinition) ? _roots[i] : null;
            }
        }

        return null;
    }

    // The field or auto-property that the member access around expression names, when it has a place of its own
    private ISymbol? FindMember(ExpressionSyntax expression, out ExpressionSyntax access)
    {
        SyntaxNode outer = expression;
        while (outer.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            outer = parenthesized;
        }

        access = expression;
        if (outer.Parent is not MemberAccessExpressionSyntax memberAccess || memberAccess.Expression != outer ||
            !memberAccess.IsKind(SyntaxKind.SimpleMemberAccessExpression))
        {
            return null;
        }

        access = memberAccess;
        var member = LoweringIdentity.ForReference(memberAccess.Name, _semanticModel).Symbol;
        return StructParts.IsPart(member) ? member : null;
    }

    /// <summary>What a member called on a parameter, or on a field of it, does with it.</summary>
    /// <param name="Reads">The parts that it reads.</param>
    /// <param name="Changes">The parts that it may change.</param>
    internal readonly record struct MemberUse(
        ImmutableArray<ParameterPart> Reads, ImmutableArray<ParameterPart> Changes);
}
