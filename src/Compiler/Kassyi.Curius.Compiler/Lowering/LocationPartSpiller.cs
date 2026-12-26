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
        CallParts Calls = CallParts.InPlace,
        Func<ExpressionSyntax, ExpressionSyntax>? BindRebound = null);

    // What is spilled of a location that a call or an indexer of the user selects
    private enum CallParts
    {
        // Nothing of the call: it is evaluated where the location stays
        InPlace,

        // Its arguments, and the indices around it
        All,

        // What the first selection of the location takes, and nothing that C# evaluates after it
        FirstSelection
    }

    /// <summary>
    /// Evaluates the parts of <paramref name="location"/> (the argument at <paramref name="index"/> of
    /// <paramref name="arguments"/>, or the target of an assignment) into temporaries via <paramref name="spill"/> when
    /// <see cref="SpilledArguments"/> requires it, returning the location with those parts replaced.
    /// </summary>
    /// <remarks>
    /// <paramref name="bindRebound"/> binds the ref variable that the location goes through to a reference when a later
    /// operand binds it to another variable (<see cref="SpilledArguments.IsReboundLater"/>), and the variable that a
    /// ref assignment in the location yields.
    /// </remarks>
    public static ExpressionSyntax SpillLocation(
        ExpressionSyntax location,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index,
        SemanticModel? model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        bool laterOnly = false,
        Func<ExpressionSyntax, ExpressionSyntax>? bindRebound = null) =>
        SpillLocation(location, ImmutableArray<ExpressionSyntax>.Empty,
            new Rule(arguments, index, model, spill, laterOnly, BindRebound: bindRebound));

    /// <summary>
    /// Evaluates the receiver and the indices of <paramref name="access"/>, whose receiver an index binds to another
    /// variable (<see cref="RefBindings.IsReceiverRebound"/>), in the C# order into temporaries and references.
    /// </summary>
    /// <remarks>The functions are those of the method above.</remarks>
    public static ExpressionSyntax SpillElement(
        ElementAccessExpressionSyntax access,
        SemanticModel model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        Func<ExpressionSyntax, ExpressionSyntax> bindRebound)
    {
        var argument = SyntaxFactory.Argument(access.WithoutTrivia())
            .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword));
        return SpillLocation(access, SyntaxFactory.SingletonSeparatedList(argument), 0, model, spill, laterOnly: true,
            bindRebound);
    }

    /// <summary>
    /// Evaluates what a target of an assignment that a call selects takes into temporaries, before the later targets
    /// and the value run: <c>Slot(a, i).F</c> becomes <c>Slot(a, t).F</c>. The call itself stays in the statement.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="arguments">The targets and the value (<see cref="DeconstructionTargets.AsArguments"/>).</param>
    /// <param name="index">The index of the target in <paramref name="arguments"/>.</param>
    /// <param name="model">The semantic model of the target.</param>
    /// <param name="spill">Evaluates a part into a temporary and gives its name.</param>
    /// <param name="firstSelectionOnly">
    /// Leaves the indices around the call where they stand: C# evaluates them after the call.
    /// </param>
    public static ExpressionSyntax SpillSelection(
        ExpressionSyntax target,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index,
        SemanticModel model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        bool firstSelectionOnly) =>
        SpillLocation(target, ImmutableArray<ExpressionSyntax>.Empty,
            new Rule(arguments, index, model, spill, LaterOnly: true,
                firstSelectionOnly ? CallParts.FirstSelection : CallParts.All));

    /// <summary>
    /// Whether the spiller evaluates a part of <paramref name="location"/> (an array, an index or a pointer), or
    /// <see langword="null"/> when the location has a form the spiller does not list.
    /// </summary>
    /// <remarks>
    /// It walks the same forms as the spiller, wrappers included, so a location it says has parts is one whose parts
    /// the spiller evaluates. A form it does not list is not called partless: the caller has to refuse it.
    /// </remarks>
    public static bool? HasParts(ExpressionSyntax location) => location switch
    {
        ParenthesizedExpressionSyntax parenthesized => HasParts(parenthesized.Expression),
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
            HasParts(suppressed.Operand),
        MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member =>
            HasParts(member.Expression),
        MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } => true,
        PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } => true,
        ElementAccessExpressionSyntax => true,
        // A name (a local, a parameter, a field, a type that qualifies a static member), this or base: nothing is
        // evaluated to select it
        SimpleNameSyntax or AliasQualifiedNameSyntax or PredefinedTypeSyntax or ThisExpressionSyntax
            or BaseExpressionSyntax => false,
        _ => null
    };

    // laterParts are the parts of the whole location that C# evaluates after this one. The forms are those of HasParts
    private static ExpressionSyntax SpillLocation(ExpressionSyntax location,
        ImmutableArray<ExpressionSyntax> laterParts, Rule rule)
    {
        switch (location)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return parenthesized.WithExpression(SpillLocation(parenthesized.Expression, laterParts, rule));
            // [WHY] x! is the variable x: the parts of x are evaluated as those of x would be
            case PostfixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
            } suppressed:
                return suppressed.WithOperand(SpillLocation(suppressed.Operand, laterParts, rule));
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
                if (rule is { Calls: CallParts.FirstSelection, Model: { } selectionModel } &&
                    SpilledArguments.SelectsByReference(receiver, selectionModel))
                {
                    return elementAccess.WithExpression(SpillLocation(receiver, afterReceiver, rule));
                }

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
            case InvocationExpressionSyntax call when rule is { Calls: not CallParts.InPlace, Model: { } callModel }:
                return SpillCall(call, laterParts, rule, callModel);
            // [WHY] C# fixes the variable that r names here, before the operand that binds r again, as the split pass of
            // the IR does for the target of a simple assignment (IrLocationSpills)
            case IdentifierNameSyntax name when rule is { BindRebound: { } bindRebound, Model: { } model } &&
                                                SpilledArguments.IsReboundLater(name, laterParts, rule.Arguments,
                                                    rule.Index, model):
                return bindRebound(name);
            // (r = ref p).P: the ref assignment runs before the operands that follow, which may use r
            case AssignmentExpressionSyntax { Right: RefExpressionSyntax } when rule.BindRebound is { } bindYielded:
                return bindYielded(location);
            default:
                // A name, this or base, or a variable that a call or a ref conditional selects: its operands are
                // evaluated where it stays. A deconstruction never binds a target of a form HasParts does not list
                return location;
        }
    }

    // <receiver by its parts>.<method>(<location by its parts>, <value>, ...)
    private static InvocationExpressionSyntax SpillCall(InvocationExpressionSyntax call,
        ImmutableArray<ExpressionSyntax> laterParts, Rule rule, SemanticModel model)
    {
        var arguments = call.ArgumentList.Arguments;
        var expression = call.Expression;
        if (expression is MemberAccessExpressionSyntax member &&
            model.GetSymbol(call) is IMethodSymbol method &&
            (!method.IsStatic || method.ReducedFrom != null))
        {
            // The receiver of p->M() is the pointer, and that of an extension method with a by-value parameter a copy
            var isValue = member.IsKind(SyntaxKind.PointerMemberAccessExpression) ||
                          method.ReducedFrom is { Parameters: [{ RefKind: RefKind.None }, ..] };
            expression = member.WithExpression(isValue
                ? SpillPart(member.Expression, PartsAfter(-1), rule)
                : SpillLocation(member.Expression, PartsAfter(-1), rule));
        }

        var spilledArguments = ImmutableArray.CreateBuilder<ArgumentSyntax>(arguments.Count);
        for (var i = 0; i < arguments.Count; i++)
        {
            var part = arguments[i].Expression;
            var spilled = SpilledArguments.IsPassedByReference(arguments[i], model)
                ? SpillLocation(part, PartsAfter(i), rule)
                : SpillPart(part, PartsAfter(i), rule);
            spilledArguments.Add(spilled == part ? arguments[i] : arguments[i].WithExpression(spilled));
        }

        return call
            .WithExpression(expression)
            .WithArgumentList(call.ArgumentList.WithArguments(
                SyntaxFactory.SeparatedList(spilledArguments, arguments.GetSeparators())));

        // The arguments after the one at position, then the parts around the call
        ImmutableArray<ExpressionSyntax> PartsAfter(int position)
        {
            var parts = ImmutableArray.CreateBuilder<ExpressionSyntax>(
                arguments.Count - position - 1 + laterParts.Length);
            for (var i = position + 1; i < arguments.Count; i++)
            {
                parts.Add(arguments[i].Expression);
            }

            parts.AddRange(laterParts);
            return parts.ToImmutable();
        }
    }

    // An array, a pointer or an index: a value, evaluated once unless it can stay in place
    private static ExpressionSyntax SpillPart(ExpressionSyntax part, ImmutableArray<ExpressionSyntax> laterParts,
        Rule rule) =>
        SpilledArguments.CanPartStayInPlace(part, laterParts, rule.Arguments, rule.Index, rule.Model, rule.LaterOnly)
            ? part
            : rule.Spill(part);
}
