namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Spills the parts that select a storage location (array or pointer receiver, indices, pointer of <c>*p</c> or
/// <c>p-&gt;F</c>) into temporaries before the statement or call, keeping the location itself in place
/// (<see cref="SpilledArguments"/>).
/// </summary>
internal static class LocationPartSpiller
{
    // What every part of one location is spilled by: the arguments of the public method
    private readonly record struct Rule(
        SeparatedSyntaxList<ArgumentSyntax> Arguments,
        int Index,
        SemanticModel? Model,
        Func<ExpressionSyntax, ExpressionSyntax> Spill,
        bool LaterOnly,
        Func<ExpressionSyntax, ExpressionSyntax>? Visit);

    /// <summary>
    /// Evaluates the parts of <paramref name="location"/> (the argument at <paramref name="index"/> of
    /// <paramref name="arguments"/>, or the target of an assignment) into temporaries via <paramref name="spill"/> when
    /// <see cref="SpilledArguments"/> requires it, returning the location with those parts replaced.
    /// </summary>
    /// <remarks>
    /// <paramref name="visit"/> hoists the splits of a part when the location is given as written: it is called on each
    /// part in turn, right before the part is spilled, so that a split in an index runs after the array is read.
    /// Without it, the splits of the location are already hoisted.
    /// </remarks>
    public static ExpressionSyntax SpillLocation(
        ExpressionSyntax location,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index,
        SemanticModel? model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        bool laterOnly = false,
        Func<ExpressionSyntax, ExpressionSyntax>? visit = null) =>
        SpillLocation(location, ImmutableArray<ExpressionSyntax>.Empty,
            new Rule(arguments, index, model, spill, laterOnly, visit));

    // laterParts are the parts of the whole location that C# evaluates after this one
    private static ExpressionSyntax SpillLocation(ExpressionSyntax location,
        ImmutableArray<ExpressionSyntax> laterParts, Rule rule)
    {
        switch (location)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return parenthesized.WithExpression(SpillLocation(parenthesized.Expression, laterParts, rule));
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member:
                return member.WithExpression(SpillLocation(member.Expression, laterParts, rule));
            case MemberAccessExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PointerMemberAccessExpression
            } pointerMember:
                return pointerMember.WithExpression(SpillPart(pointerMember.Expression, laterParts, rule));
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } indirection:
                return indirection.WithOperand(SpillPart(indirection.Operand, laterParts, rule));
            case ElementAccessExpressionSyntax elementAccess:
                // The receiver of an element is a value, evaluated once, or a location of its own
                var receiver = elementAccess.Expression;
                var afterReceiver = SpilledArguments.PartsAfter(elementAccess, -1, laterParts);
                var spilledReceiver = rule.Model != null && SpilledArguments.IsValueReceiver(receiver, rule.Model)
                    ? SpillPart(receiver, afterReceiver, rule)
                    : SpillLocation(receiver, afterReceiver, rule);
                var indices = elementAccess.ArgumentList.Arguments;
                var spilledIndices = ImmutableArray.CreateBuilder<ArgumentSyntax>(indices.Count);
                for (var i = 0; i < indices.Count; i++)
                {
                    var part = indices[i].Expression;
                    var spilled = SpillPart(part, SpilledArguments.PartsAfter(elementAccess, i, laterParts), rule);
                    spilledIndices.Add(spilled == part ? indices[i] : indices[i].WithExpression(spilled));
                }

                return elementAccess
                    .WithExpression(spilledReceiver)
                    .WithArgumentList(elementAccess.ArgumentList.WithArguments(
                        SyntaxFactory.SeparatedList(spilledIndices, indices.GetSeparators())));
            default:
                return rule.Visit?.Invoke(location) ?? location;
        }
    }

    // An array, a pointer or an index: a value, evaluated once unless it can stay in place
    private static ExpressionSyntax SpillPart(ExpressionSyntax part, ImmutableArray<ExpressionSyntax> laterParts,
        Rule rule)
    {
        if (SpilledArguments.CanPartStayInPlace(part, laterParts, rule.Arguments, rule.Index, rule.Model,
                rule.LaterOnly))
        {
            return part;
        }

        var visited = rule.Visit?.Invoke(part) ?? part;
        // A part that is itself a hoisted call is already its temporary
        return visited is IdentifierNameSyntax && part is not IdentifierNameSyntax ? visited : rule.Spill(visited);
    }
}
