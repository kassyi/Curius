namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>What the lowering does with one target of a deconstruction to keep the order C# evaluates it in.</summary>
internal enum DeconstructionTargetKind
{
    /// <summary>
    /// Nothing is evaluated before the value: a local, a parameter, a field of one, a discard, a declaration or a
    /// property without a receiver part. A ref variable that a later target or the value binds to another variable is
    /// still bound to a reference first (<see cref="SpilledArguments.IsReboundLater"/>).
    /// </summary>
    InPlace,

    /// <summary>
    /// The parts that select the location (the array and the indices of an element, the pointer of <c>*p</c> and
    /// <c>p->F</c>, the receiver of a setter) are evaluated before the value; the location stays in place.
    /// </summary>
    ValueParts,

    /// <summary>
    /// The location is a variable that a call, a property, a ref conditional or a span indexer selects: it is bound to
    /// a reference before the value, where the form keeps references.
    /// </summary>
    Reference,

    /// <summary>
    /// A setter on a variable that a span indexer or a call selects (<c>span[i].P</c>): the variable is bound to a
    /// reference before the value, and the indices of an indexer are evaluated after it. Only
    /// <see cref="DeconstructionTargets.ClassifyRebinding"/> gives it.
    /// </summary>
    SetterOnReference,

    /// <summary>A tuple of targets: its leaves are classified one by one.</summary>
    Nested,

    /// <summary>
    /// A form the classifier does not list, or a setter whose receiver a call selects. The rewriter leaves the
    /// assignment as it was, so it is not bound; the analyzer reports the setter of a call's result (CURI0062) where a
    /// split follows, but not yet the setter of a span element (#3044).
    /// </summary>
    Unknown
}

/// <summary>
/// The closed classification of the targets of a deconstruction <c>(t0, t1, ...) = value</c>. C# evaluates the parts of
/// every target from left to right before the value and stores after it (the C# specification, deconstruction
/// assignment), where a lowering that hoists a split point out of the value would evaluate them after it.
/// <see cref="WarpInstructionRewriter"/> binds each leaf by its kind.
/// </summary>
internal static class DeconstructionTargets
{
    /// <summary>The kind of <paramref name="leaf"/>, a target of a deconstruction or a tuple of targets.</summary>
    public static DeconstructionTargetKind Classify(ExpressionSyntax leaf, SemanticModel model)
    {
        var target = leaf.UnwrapParenthesesAndNullForgiving();
        return target switch
        {
            TupleExpressionSyntax => DeconstructionTargetKind.Nested,
            DeclarationExpressionSyntax or ThisExpressionSyntax or BaseExpressionSyntax =>
                DeconstructionTargetKind.InPlace,
            IdentifierNameSyntax name => ClassifyName(name, model),
            MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or InvocationExpressionSyntax
                or ConditionalExpressionSyntax => ClassifyLocation(target, leaf, model),
            // (r = ref p) is the variable that r names after it
            AssignmentExpressionSyntax { Right: RefExpressionSyntax } => ClassifyLocation(target, leaf, model),
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } =>
                ClassifyLocation(target, leaf, model),
            _ => DeconstructionTargetKind.Unknown
        };
    }

    /// <summary>
    /// The kind of <paramref name="target"/>, a target of an assignment that holds a ref assignment, on the stack models:
    /// <see cref="Classify"/>, and the setters that it does not know. One on the variable that a ref assignment yields
    /// (<c>(r = ref p).P</c>) has parts, and one on a variable selected by reference (<c>span[i].P</c>) is a
    /// <see cref="DeconstructionTargetKind.SetterOnReference"/>.
    /// </summary>
    public static DeconstructionTargetKind ClassifyRebinding(ExpressionSyntax target, SemanticModel model)
    {
        var kind = Classify(target, model);
        if (kind != DeconstructionTargetKind.Unknown)
        {
            return kind;
        }

        if (IsThroughRefAssignment(target))
        {
            return DeconstructionTargetKind.ValueParts;
        }

        return AccessorReceiver(target.UnwrapParenthesesAndNullForgiving(), model) is { } receiver &&
               SpilledArguments.SelectsByReference(receiver, model)
            ? DeconstructionTargetKind.SetterOnReference
            : DeconstructionTargetKind.Unknown;
    }

    /// <summary>
    /// The receiver of <paramref name="target"/>, a property or an indexer without its wrappers, or
    /// <see langword="null"/> when it is not one or has no receiver.
    /// </summary>
    public static ExpressionSyntax? AccessorReceiver(ExpressionSyntax target, SemanticModel model) => target switch
    {
        MemberAccessExpressionSyntax member when model.GetSymbol(member) is IPropertySymbol => member.Expression,
        ElementAccessExpressionSyntax element when model.GetSymbol(element) is IPropertySymbol => element.Expression,
        _ => null
    };

    /// <summary>
    /// Whether <paramref name="location"/> already goes through the references and temporaries of
    /// <see cref="ConditionalEvaluationRewriter"/>.
    /// </summary>
    public static bool IsBound(ExpressionSyntax location) =>
        location.HasAnnotations(LoweringAnnotations.BoundTargetAnnotationKind);

    /// <summary>
    /// The targets of <paramref name="targets"/> that are not tuples, in the order C# evaluates them: nested tuples are
    /// flattened.
    /// </summary>
    public static ImmutableArray<ExpressionSyntax> Leaves(TupleExpressionSyntax targets)
    {
        var leaves = ImmutableArray.CreateBuilder<ExpressionSyntax>(targets.Arguments.Count);
        CollectLeaves(targets, leaves);
        return leaves.ToImmutable();
    }

    /// <summary>
    /// <c>ref &lt;leaf 0&gt;, ..., ref &lt;leaf n&gt;, &lt;value&gt;</c> as the arguments of a call, which
    /// <see cref="SpilledArguments"/> reads: a later argument is what runs after a leaf, and a leaf is a location.
    /// </summary>
    public static SeparatedSyntaxList<ArgumentSyntax> AsArguments(ImmutableArray<ExpressionSyntax> leaves,
        ExpressionSyntax value)
    {
        var arguments = ImmutableArray.CreateBuilder<ArgumentSyntax>(leaves.Length + 1);
        foreach (var leaf in leaves)
        {
            arguments.Add(SyntaxFactory.Argument(leaf.WithoutTrivia())
                .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword)));
        }

        arguments.Add(SyntaxFactory.Argument(value.WithoutTrivia()));
        return SyntaxFactory.SeparatedList(arguments);
    }

    /// <summary>
    /// Whether <see cref="WarpInstructionRewriter"/> binds the targets of <paramref name="assignment"/> before its
    /// value: a deconstruction whose leaves all have a kind that the rewriter handles. A stack body that reaches
    /// <c>Warp.ActiveMask()</c> keeps the C# order for such an assignment, so the analyzer accepts a reference target
    /// there (CURI0062), unless a split runs only on one branch of the value: <see cref="ConditionalEvaluationRewriter"/>
    /// moves it in front of the statement, and binds the targets before it only when the assignment holds a ref
    /// assignment.
    /// </summary>
    public static bool BindsBeforeValue(AssignmentExpressionSyntax assignment, SemanticModel model)
    {
        if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
            assignment.Left is not TupleExpressionSyntax targets)
        {
            return false;
        }

        foreach (var leaf in Leaves(targets))
        {
            if (Classify(leaf, model) is not (DeconstructionTargetKind.InPlace or DeconstructionTargetKind.ValueParts
                or DeconstructionTargetKind.Reference))
            {
                return false;
            }
        }

        return true;
    }

    // (r = ref p).A.B[i], where only fields, properties and elements stand after the ref assignment
    private static bool IsThroughRefAssignment(ExpressionSyntax target)
    {
        while (true)
        {
            switch (target.UnwrapParenthesesAndNullForgiving())
            {
                case MemberAccessExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
                } member:
                    target = member.Expression;
                    continue;
                case ElementAccessExpressionSyntax element:
                    target = element.Expression;
                    continue;
                case AssignmentExpressionSyntax { Right: RefExpressionSyntax }:
                    return true;
                default:
                    return false;
            }
        }
    }

    private static void CollectLeaves(TupleExpressionSyntax tuple, ImmutableArray<ExpressionSyntax>.Builder leaves)
    {
        foreach (var argument in tuple.Arguments)
        {
            if (argument.Expression.UnwrapParentheses() is TupleExpressionSyntax nested)
            {
                CollectLeaves(nested, leaves);
            }
            else
            {
                leaves.Add(argument.Expression);
            }
        }
    }

    // A name has no part to evaluate. A property that returns by reference is called when the target is bound
    private static DeconstructionTargetKind ClassifyName(IdentifierNameSyntax name, SemanticModel model) =>
        model.GetSymbol(name) switch
        {
            // A name without a symbol is a temporary of the lowering, a discard has a symbol of its own
            null or IDiscardSymbol or ILocalSymbol or IParameterSymbol or IFieldSymbol =>
                DeconstructionTargetKind.InPlace,
            IPropertySymbol { RefKind: RefKind.None } => DeconstructionTargetKind.InPlace,
            IPropertySymbol => DeconstructionTargetKind.Reference,
            _ => DeconstructionTargetKind.Unknown
        };

    // target is leaf without its wrappers (parentheses, x!)
    private static DeconstructionTargetKind ClassifyLocation(ExpressionSyntax target, ExpressionSyntax leaf,
        SemanticModel model)
    {
        if (model.GetSafeOperation(target) is not { } operation)
        {
            return DeconstructionTargetKind.Unknown;
        }

        if (!operation.IsVariable())
        {
            return ClassifyAccessor(target, leaf, model);
        }

        // [WHY] A call, a property, a ref conditional or a span indexer selects the variable, so what the statement
        // evaluates again after the value would select another one: the reference is bound before the value
        if (SpilledArguments.SelectsByReference(target, model))
        {
            return DeconstructionTargetKind.Reference;
        }

        return ByLocationParts(leaf);
    }

    // A property or an indexer without ref return: C# evaluates its receiver and indices first and calls the setter
    // when it stores. A receiver that a call or a ref property selects has no form to bind here
    private static DeconstructionTargetKind ClassifyAccessor(ExpressionSyntax target, ExpressionSyntax leaf,
        SemanticModel model)
    {
        if (AccessorReceiver(target, model) is not { } receiver || SpilledArguments.SelectsByReference(receiver, model))
        {
            return DeconstructionTargetKind.Unknown;
        }

        return ByLocationParts(leaf);
    }

    // [WHY] ValueParts is bound by LocationPartSpiller, so the leaf as written (wrappers such as x! included) is
    // classified by the forms the spiller walks: a form it does not list has no binding and is Unknown
    private static DeconstructionTargetKind ByLocationParts(ExpressionSyntax leaf) =>
        LocationPartSpiller.HasParts(leaf) switch
        {
            true => DeconstructionTargetKind.ValueParts,
            false => DeconstructionTargetKind.InPlace,
            null => DeconstructionTargetKind.Unknown
        };
}
