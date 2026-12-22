using Kassyi.Curius.Compiler.Transpiler.Helpers.Calls;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The operands that a span or array method writes (<c>Fill</c>, <c>Clear</c>, <c>Reverse</c>, <c>Sort</c>,
/// <c>CopyTo</c> into it, <c>Array.Copy</c> into it), as the expressions of the call: the receiver of an instance or
/// extension call counts as the first operand, and the arguments follow in parameter order, also when the call names
/// them in another order.
/// </summary>
internal static class WrittenSpanOperands
{
    private static readonly ImmutableArray<int> s_firstOperand = ImmutableArray.Create(0);
    private static readonly ImmutableArray<int> s_secondOperand = ImmutableArray.Create(1);
    private static readonly ImmutableArray<int> s_thirdOperand = ImmutableArray.Create(2);
    private static readonly ImmutableArray<int> s_sortOperands = ImmutableArray.Create(0, 1);

    private static readonly ImmutableArray<int> s_secondAndThirdOperand = ImmutableArray.Create(1, 2);
    private static readonly ImmutableArray<int> s_thirdAndFourthOperand = ImmutableArray.Create(2, 3);
    private static readonly ImmutableArray<int> s_fourthAndFifthOperand = ImmutableArray.Create(3, 4);

    /// <summary>
    /// The operands that <paramref name="method"/>, called by <paramref name="invocation"/>, writes, with the arguments
    /// that bound the written elements; empty for a method that writes none. <c>Array.Sort(keys, items)</c> reorders the
    /// items only when they are an array.
    /// </summary>
    public static ImmutableArray<WrittenSpanOperand> Of(InvocationExpressionSyntax invocation, IMethodSymbol method,
        SemanticModel model)
    {
        var kind = SpanWriteClassifier.ClassifyMethod(method);
        var indexes = WrittenIndexes(kind);
        if (indexes.IsEmpty)
        {
            return ImmutableArray<WrittenSpanOperand>.Empty;
        }

        var operands = OperandsOf(invocation, method);
        var bounds = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        foreach (var index in BoundIndexes(kind))
        {
            if (index < operands.Length)
            {
                bounds.Add(operands[index]);
            }
        }

        // CopyTo writes as many elements as its source holds
        if (kind is SpanMemberKind.CopyTo or SpanMemberKind.TryCopyTo && operands.Length > 0)
        {
            AddLengthBounds(operands[0], model, bounds);
        }

        var writtenBounds = bounds.ToImmutable();
        var written = ImmutableArray.CreateBuilder<WrittenSpanOperand>();
        foreach (var index in indexes)
        {
            var isSecondSortOperand = kind == SpanMemberKind.Sort && index == 1;
            if (index < operands.Length &&
                (!isSecondSortOperand || model.GetTypeInfo(operands[index]).Type.TryGetArrayLikeElementType(out _)))
            {
                written.Add(new WrittenSpanOperand(operands[index], writtenBounds));
            }
        }

        return written.ToImmutable();
    }

    // The expressions that the length of span depends on: the length that a slice gives, or its start and the length of
    // what it slices; the span itself where the code does not show its length. The start of a slice with a length of its
    // own is not one: such slices of different elements are equally long
    private static void AddLengthBounds(ExpressionSyntax span, SemanticModel model,
        ImmutableArray<ExpressionSyntax>.Builder bounds)
    {
        while (true)
        {
            switch (span)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    span = parenthesized.Expression;
                    continue;
                case InvocationExpressionSyntax invocation when
                    model.GetSymbol(invocation) is IMethodSymbol method && SpanWriteClassifier.IsPureViewMethod(method):
                    var operands = OperandsOf(invocation, method);
                    if (operands.Length is 0 or > 3)
                    {
                        bounds.Add(span);
                        return;
                    }

                    if (operands.Length > 1)
                    {
                        bounds.Add(operands[operands.Length - 1]);
                    }

                    if (operands.Length == 3)
                    {
                        return;
                    }

                    span = operands[0];
                    continue;
                default:
                    bounds.Add(span);
                    return;
            }
        }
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

        foreach (var parameter in method.Parameters)
        {
            // No writing method has an optional parameter before an operand or a bound
            if (ArgumentMatchingHelper.FindArgument(invocation.ArgumentList.Arguments, parameter) is { } argument)
            {
                operands.Add(argument.Expression);
            }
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

    // Array.Fill(array, value, start, count), Array.Clear and Array.Reverse(array, index, length),
    // Array.Copy(source, destination, length), Array.Copy(source, sourceIndex, destination, destinationIndex, length)
    private static ImmutableArray<int> BoundIndexes(SpanMemberKind kind) => kind switch
    {
        SpanMemberKind.ArrayFill4 => s_thirdAndFourthOperand,
        SpanMemberKind.ArrayClear3 or SpanMemberKind.ArrayReverse3 => s_secondAndThirdOperand,
        SpanMemberKind.ArrayCopy3 => s_thirdOperand,
        SpanMemberKind.ArrayCopy5 => s_fourthAndFifthOperand,
        _ => ImmutableArray<int>.Empty
    };
}
