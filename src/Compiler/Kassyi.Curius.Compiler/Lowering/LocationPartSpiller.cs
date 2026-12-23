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
        Func<ExpressionSyntax, ExpressionSyntax>? Visit,
        Func<ExpressionSyntax, ExpressionSyntax, ExpressionSyntax>? BindRebound);

    /// <summary>
    /// Evaluates the parts of <paramref name="location"/> (the argument at <paramref name="index"/> of
    /// <paramref name="arguments"/>, or the target of an assignment) into temporaries via <paramref name="spill"/> when
    /// <see cref="SpilledArguments"/> requires it, returning the location with those parts replaced.
    /// </summary>
    /// <remarks>
    /// <paramref name="visit"/> hoists the splits of a part when the location is given as written: it is called on each
    /// part in turn, right before the part is spilled, so that a split in an index runs after the array is read.
    /// Without it, the splits of the location are already hoisted. <paramref name="bindRebound"/> binds the ref variable
    /// that the location goes through to a reference when a later operand binds it to another variable
    /// (<see cref="SpilledArguments.IsReboundLater"/>), and the variable that a ref assignment in the location yields; it
    /// is given the variable with its splits hoisted, and as written.
    /// </remarks>
    public static ExpressionSyntax SpillLocation(
        ExpressionSyntax location,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index,
        SemanticModel? model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        bool laterOnly = false,
        Func<ExpressionSyntax, ExpressionSyntax>? visit = null,
        Func<ExpressionSyntax, ExpressionSyntax, ExpressionSyntax>? bindRebound = null) =>
        SpillLocation(location, ImmutableArray<ExpressionSyntax>.Empty,
            new Rule(arguments, index, model, spill, laterOnly, visit, bindRebound));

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

    /// <summary>
    /// Evaluates what selects <paramref name="target"/>, the assignment target of kind <paramref name="kind"/> at
    /// <paramref name="index"/> of <paramref name="arguments"/> (<see cref="DeconstructionTargets.AsArguments"/>), before
    /// what follows it, and returns the target through the temporaries and references.
    /// </summary>
    /// <remarks>The functions are those of the other method.</remarks>
    public static ExpressionSyntax BindTarget(
        ExpressionSyntax target,
        DeconstructionTargetKind kind,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index,
        SemanticModel model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        Func<ExpressionSyntax, ExpressionSyntax>? visit,
        Func<ExpressionSyntax, ExpressionSyntax, ExpressionSyntax> bindReference) => kind switch
    {
        DeconstructionTargetKind.InPlace or DeconstructionTargetKind.ValueParts =>
            SpillLocation(target, arguments, index, model, spill, laterOnly: true, visit, bindReference),
        DeconstructionTargetKind.Reference => bindReference(visit?.Invoke(target) ?? target, target),
        DeconstructionTargetKind.SetterOnReference =>
            BindSetter(target, arguments, index, model, spill, visit, bindReference),
        _ => throw new InvalidOperationException(
            $"An assignment target of kind {kind} has no lowering: {target.Kind()}.")
    };

    // span[i].P or span[i][j]: ref var __curius_ref_<n> = ref span[i]; and then the indices of the accessor
    private static ExpressionSyntax BindSetter(
        ExpressionSyntax target,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index,
        SemanticModel model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        Func<ExpressionSyntax, ExpressionSyntax>? visit,
        Func<ExpressionSyntax, ExpressionSyntax, ExpressionSyntax> bindReference)
    {
        var accessor = target.UnwrapParenthesesAndNullForgiving();
        var receiver = DeconstructionTargets.AccessorReceiver(accessor, model)
                       ?? throw new InvalidOperationException($"A {accessor.Kind()} is not a setter with a receiver.");
        var reference = bindReference(visit?.Invoke(receiver) ?? receiver, receiver).WithTriviaFrom(receiver);
        if (accessor is not ElementAccessExpressionSyntax element)
        {
            return target.ReplaceNode(receiver, reference);
        }

        var indices = element.ArgumentList.Arguments;
        var rule = new Rule(arguments, index, model, spill, LaterOnly: true, visit, bindReference);
        var spilled = ImmutableArray.CreateBuilder<ArgumentSyntax>(indices.Count);
        for (var i = 0; i < indices.Count; i++)
        {
            spilled.Add(indices[i].WithExpression(
                SpillPart(indices[i].Expression, SpilledArguments.PartsAfter(element, i, []), rule)));
        }

        return target.ReplaceNode(element, element
            .WithExpression(reference)
            .WithArgumentList(element.ArgumentList.WithArguments(
                SyntaxFactory.SeparatedList(spilled, indices.GetSeparators()))));
    }

    /// <summary>
    /// Evaluates the receiver and the indices of <paramref name="access"/>, whose receiver an index binds to another
    /// variable (<see cref="RefBindings.IsReceiverRebound"/>), in the C# order into temporaries and references.
    /// </summary>
    /// <remarks>The functions are those of the first method.</remarks>
    public static ExpressionSyntax BindElement(
        ElementAccessExpressionSyntax access,
        SemanticModel model,
        Func<ExpressionSyntax, ExpressionSyntax> spill,
        Func<ExpressionSyntax, ExpressionSyntax>? visit,
        Func<ExpressionSyntax, ExpressionSyntax, ExpressionSyntax> bindReference)
    {
        var argument = SyntaxFactory.Argument(access.WithoutTrivia())
            .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword));
        return SpillLocation(access, SyntaxFactory.SingletonSeparatedList(argument), 0, model, spill, laterOnly: true,
            visit, bindReference);
    }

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
            // [WHY] C# fixes the variable that r names here, before the operand that binds r again, as the split pass of
            // the IR does for the target of a simple assignment (IrLocationSpills)
            case IdentifierNameSyntax name when rule is { BindRebound: { } bindRebound, Model: { } model } &&
                                                SpilledArguments.IsReboundLater(name, laterParts, rule.Arguments,
                                                    rule.Index, model):
                return bindRebound(name, name);
            // (r = ref p).P: the ref assignment runs before the operands that follow, which may use r
            case AssignmentExpressionSyntax { Right: RefExpressionSyntax } when rule.BindRebound is { } bindYielded:
                return bindYielded(rule.Visit?.Invoke(location) ?? location, location);
            default:
                // A name, this or base, or a variable that a call or a ref conditional selects: its operands are
                // evaluated where it stays. A deconstruction never binds a target of a form HasParts does not list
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
