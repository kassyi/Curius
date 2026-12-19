namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The operands that a span or array method writes (<c>Fill</c>, <c>Clear</c>, <c>Reverse</c>, <c>Sort</c>,
/// <c>CopyTo</c> into it, <c>Array.Copy</c> into it), as the expressions of the call: the receiver of an instance or
/// extension call counts as the first operand.
/// </summary>
internal static class WrittenSpanOperands
{
    private static readonly ImmutableArray<int> s_firstOperand = ImmutableArray.Create(0);
    private static readonly ImmutableArray<int> s_secondOperand = ImmutableArray.Create(1);
    private static readonly ImmutableArray<int> s_thirdOperand = ImmutableArray.Create(2);
    private static readonly ImmutableArray<int> s_sortOperands = ImmutableArray.Create(0, 1);

    /// <summary>
    /// The operand expressions that <paramref name="method"/>, called by <paramref name="invocation"/>, writes; empty
    /// for a method that writes none. <c>Array.Sort(keys, items)</c> reorders the items only when they are an array.
    /// </summary>
    public static ImmutableArray<ExpressionSyntax> Of(InvocationExpressionSyntax invocation, IMethodSymbol method,
        SemanticModel model)
    {
        var kind = SpanWriteClassifier.ClassifyMethod(method);
        var indexes = WrittenIndexes(kind);
        if (indexes.IsEmpty)
        {
            return ImmutableArray<ExpressionSyntax>.Empty;
        }

        var operands = OperandsOf(invocation, method);
        var written = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        foreach (var index in indexes)
        {
            var isSecondSortOperand = kind == SpanMemberKind.Sort && index == 1;
            if (index < operands.Length &&
                (!isSecondSortOperand || model.GetTypeInfo(operands[index]).Type.TryGetArrayLikeElementType(out _)))
            {
                written.Add(operands[index]);
            }
        }

        return written.ToImmutable();
    }

    private static ImmutableArray<ExpressionSyntax> OperandsOf(InvocationExpressionSyntax invocation,
        IMethodSymbol method)
    {
        var operands = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        if (invocation.Expression is MemberAccessExpressionSyntax access &&
            (!method.IsStatic || method.ReducedFrom != null))
        {
            operands.Add(access.Expression);
        }

        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            operands.Add(argument.Expression);
        }

        return operands.ToImmutable();
    }

    private static ImmutableArray<int> WrittenIndexes(SpanMemberKind kind) => kind switch
    {
        SpanMemberKind.Fill or SpanMemberKind.Clear or SpanMemberKind.Reverse or
            SpanMemberKind.ArrayFill2 or SpanMemberKind.ArrayFill4 or SpanMemberKind.ArrayClear1 or
            SpanMemberKind.ArrayClear3 or SpanMemberKind.ArrayReverse1 or
            SpanMemberKind.ArrayReverse3 => s_firstOperand,
        SpanMemberKind.Sort => s_sortOperands,
        SpanMemberKind.CopyTo or SpanMemberKind.TryCopyTo or SpanMemberKind.ArrayCopy3 => s_secondOperand,
        SpanMemberKind.ArrayCopy5 => s_thirdOperand,
        _ => ImmutableArray<int>.Empty
    };
}
