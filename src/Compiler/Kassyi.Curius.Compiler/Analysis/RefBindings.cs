namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The <c>ref</c> locals and by-reference parameters that a ref assignment inside an expression binds to another
/// variable (<c>r.X = (r = ref p).X + 1</c>).
/// </summary>
/// <remarks>
/// <para>
/// Using a ref variable as a location reads its binding, and <c>r = ref p</c> writes it. <see cref="ExpressionEffects"/>
/// and the effects of the IR record both under the symbol of the ref variable; what the variable refers to is
/// <see cref="VariableSet.Memory"/>.
/// </para>
/// <para>
/// [WHY] A binding that changes only in statements of its own (<c>r = ref p;</c>, an incrementor of a <c>for</c>) has no
/// operand next to it that could see the change, so it is not recorded, and such a variable stays free of effects.
/// </para>
/// <para>
/// Computed once per member declaration; the cache holds spans for the reason that <see cref="AliasedVariables"/> gives.
/// </para>
/// </remarks>
internal static class RefBindings
{
    private static readonly ConditionalWeakTable<SyntaxNode, HashSet<TextSpan>> s_rebound = new();

    /// <summary>
    /// Whether <paramref name="variable"/> is a ref local or by-reference parameter that an expression of its member
    /// binds to another variable.
    /// </summary>
    public static bool IsReboundInExpression(ISymbol variable, Compilation compilation) =>
        IsRefVariable(variable) &&
        variable.DeclaringSyntaxReferences is [var reference, ..] &&
        compilation.ContainsSyntaxTree(reference.SyntaxTree) &&
        AliasedVariables.GetOutermostMember(reference.GetSyntax()) is { } member &&
        s_rebound.GetValue(member, m => Collect(m, compilation)).Contains(reference.Span);

    /// <summary>
    /// Whether <paramref name="variable"/> is a ref local or by-reference parameter: a set of effects names one only for
    /// its binding.
    /// </summary>
    public static bool IsRefVariable(object variable) =>
        variable is ILocalSymbol { IsRef: true } or IParameterSymbol { RefKind: not RefKind.None };

    /// <summary>
    /// Whether an argument of <paramref name="access"/> binds a ref variable that its receiver uses to another variable
    /// (<c>r[(r = ref p).X]</c>): C# finds the receiver first, so it is still the variable bound before.
    /// </summary>
    public static bool IsReceiverRebound(ElementAccessExpressionSyntax access, SemanticModel model)
    {
        // Only a ref assignment written in the arguments can bind the variable: no call can bind it from outside
        if (!access.ArgumentList.DescendantNodes()
                .AsStackEnumerable()
                .Any(static node => node is AssignmentExpressionSyntax { Right: RefExpressionSyntax }))
        {
            return false;
        }

        var receiver = ExpressionEffects.OfLocation(access.Expression, model);
        return access.ArgumentList.Arguments
            .AsStackEnumerable()
            .Any((receiver, model), static (argument, s) =>
                s.receiver.IsReboundBy(ExpressionEffects.Of(argument.Expression, s.model))
            );
    }

    /// <summary>
    /// Whether nothing reads the value of <paramref name="assignment"/>: a statement, or an initializer or incrementor
    /// of a <c>for</c>.
    /// </summary>
    public static bool IsStatement(AssignmentExpressionSyntax assignment) =>
        assignment.Parent is ExpressionStatementSyntax ||
        (assignment.Parent is ForStatementSyntax loop && loop.Condition != assignment);

    private static HashSet<TextSpan> Collect(SyntaxNode member, Compilation compilation)
    {
        var model = compilation.GetCachedSemanticModel(member.SyntaxTree);
        var rebound = new HashSet<TextSpan>();
        foreach (var node in member.DescendantNodesAndSelf())
        {
            if (node is AssignmentExpressionSyntax { Right: RefExpressionSyntax } assignment &&
                !IsStatement(assignment) &&
                model.GetSymbolInfo(assignment.Left.UnwrapParentheses()).Symbol is { } variable &&
                IsRefVariable(variable) &&
                variable.DeclaringSyntaxReferences is [var reference, ..])
            {
                rebound.Add(reference.Span);
            }
        }

        return rebound;
    }
}
