namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>What the lowering does with one target of an assignment to keep the order C# evaluates it in.</summary>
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

    /// <summary>A tuple of targets: its leaves are classified one by one.</summary>
    Nested,

    /// <summary>
    /// A property or an indexer without ref return whose receiver is a variable of the kind <see cref="Reference"/>
    /// (<c>Slot(ref s).Prop</c>, <c>span[i].Prop</c>): the receiver is bound to a reference before the value, and the
    /// setter is called on it after the value.
    /// </summary>
    SetterOfReference,

    /// <summary>
    /// A form the classifier does not list. The binder leaves the assignment as it was.
    /// </summary>
    Unknown
}

/// <summary>
/// The closed classification of the targets of a deconstruction <c>(t0, t1, ...) = value</c>, and of the one target of
/// a simple assignment. C# evaluates the parts of every target from left to right before the value
/// and stores after it (the C# specification, deconstruction assignment), where a lowering that hoists a split point
/// out of the value would evaluate them after it. <see cref="SplitAssignmentBinder"/> binds each leaf by its kind.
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
    /// The kind of <paramref name="target"/>, a target of an assignment that <see cref="SplitAssignmentBinder"/> binds
    /// on the stack models: <see cref="Classify"/>, and a setter on the variable that a ref assignment yields
    /// (<c>(r = ref p).P</c>), which has parts.
    /// </summary>
    public static DeconstructionTargetKind ClassifyRebinding(ExpressionSyntax target, SemanticModel model)
    {
        var kind = Classify(target, model);
        return kind == DeconstructionTargetKind.Unknown && IsThroughRefAssignment(target)
            ? DeconstructionTargetKind.ValueParts
            : kind;
    }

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
    /// The elements of the tuple literal that <paramref name="value"/> is, in the order C# evaluates them, with those
    /// of nested literals in their place; empty when it is no literal. The conversions of a cast run after the
    /// elements.
    /// </summary>
    public static ImmutableArray<ExpressionSyntax> Elements(ExpressionSyntax value) => value switch
    {
        TupleExpressionSyntax tuple => Leaves(tuple),
        ParenthesizedExpressionSyntax parenthesized => Elements(parenthesized.Expression),
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
            Elements(suppressed.Operand),
        CastExpressionSyntax cast => Elements(cast.Expression),
        _ => ImmutableArray<ExpressionSyntax>.Empty
    };

    /// <summary>
    /// The deconstruction whose value <paramref name="tuple"/> is, or is a literal in, with nothing around it but tuple
    /// literals, parentheses, <c>x!</c> and casts; <see langword="null"/> when there is none.
    /// </summary>
    public static AssignmentExpressionSyntax? FindDeconstructionOf(TupleExpressionSyntax tuple)
    {
        SyntaxNode node = tuple;
        while (node.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax or TupleExpressionSyntax
                   or ArgumentSyntax { Parent: TupleExpressionSyntax }
                   or PostfixUnaryExpressionSyntax
                   {
                       RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                   })
        {
            node = node.Parent;
        }

        return node.Parent is AssignmentExpressionSyntax assignment && assignment.Right == node ? assignment : null;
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
    /// The targets of <paramref name="assignment"/> in the order C# evaluates them: the leaves of a deconstruction,
    /// none for <c>var (x, y)</c>, and the left side of any other assignment.
    /// </summary>
    public static ImmutableArray<ExpressionSyntax> Leaves(AssignmentExpressionSyntax assignment) =>
        LeavesOfTarget(assignment.Left);

    /// <summary>
    /// The targets that <paramref name="target"/>, the left side of an assignment, holds, in the order C# evaluates
    /// them.
    /// </summary>
    public static ImmutableArray<ExpressionSyntax> LeavesOfTarget(ExpressionSyntax target) => target switch
    {
        TupleExpressionSyntax targets => Leaves(targets),
        DeclarationExpressionSyntax => ImmutableArray<ExpressionSyntax>.Empty,
        _ => [target]
    };

    /// <summary>
    /// Whether <see cref="SplitAssignmentBinder"/> binds the targets of <paramref name="assignment"/> before its value:
    /// a deconstruction, or a simple assignment that the split pass of the IR leaves to the syntax passes for its value
    /// (<see cref="IsLeftBySplitPass"/>), whose targets all have a kind it handles.
    /// </summary>
    public static bool BindsBeforeValue(AssignmentExpressionSyntax assignment, SemanticModel model)
    {
        if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
            (assignment.Left is not (TupleExpressionSyntax or DeclarationExpressionSyntax) &&
             !IsLeftBySplitPass(assignment.Right, model)))
        {
            return false;
        }

        foreach (var leaf in Leaves(assignment))
        {
            if (Classify(leaf, model) is not (DeconstructionTargetKind.InPlace or DeconstructionTargetKind.ValueParts
                or DeconstructionTargetKind.Reference or DeconstructionTargetKind.SetterOfReference))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="assignment"/> is a deconstruction without a setter of a variable selected by reference
    /// among its targets, of which <see cref="SplitAssignmentBinder"/> binds every target. A stack body that reaches
    /// <c>Warp.ActiveMask()</c> keeps the C# order for it, so the analyzer accepts a reference target there (CURI0062).
    /// </summary>
    public static bool IsAcceptedOnMaskedStacks(AssignmentExpressionSyntax assignment, SemanticModel model) =>
        assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
        assignment.Left is TupleExpressionSyntax targets &&
        Leaves(targets)
            .AsStackEnumerable()
            .All(model, static (leaf, m) => Classify(leaf, m) is DeconstructionTargetKind.InPlace
                or DeconstructionTargetKind.ValueParts or DeconstructionTargetKind.Reference);

    /// <summary>
    /// Whether <paramref name="tuple"/> is the targets of a deconstruction, or a tuple of targets in it.
    /// </summary>
    public static bool IsTarget(TupleExpressionSyntax tuple)
    {
        SyntaxNode node = tuple;
        while (node.Parent is ParenthesizedExpressionSyntax or ArgumentSyntax { Parent: TupleExpressionSyntax }
               or TupleExpressionSyntax)
        {
            node = node.Parent;
        }

        return node.Parent is AssignmentExpressionSyntax assignment && assignment.Left == node;
    }

    // A tuple literal and a user-defined && or || have no IR expression, so a statement whose value holds one reaches
    // the syntax passes with its splits. [WHY] A ??= has none either and is not listed: a split in its value runs even
    // where the target is not null (#3130)
    private static bool IsLeftBySplitPass(ExpressionSyntax value, SemanticModel model) =>
        value.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(model, static (node, m) => node is TupleExpressionSyntax ||
                                            (node is BinaryExpressionSyntax binary &&
                                             OperatorMacroSyntax.IsUserDefinedShortCircuit(binary, m)));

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
            if (argument.Expression.UnwrapParenthesesAndNullForgiving() is TupleExpressionSyntax nested)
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
    // when it stores
    private static DeconstructionTargetKind ClassifyAccessor(ExpressionSyntax target, ExpressionSyntax leaf,
        SemanticModel model)
    {
        var receiver = target switch
        {
            MemberAccessExpressionSyntax member when model.GetSymbol(member) is IPropertySymbol => member.Expression,
            ElementAccessExpressionSyntax element when model.GetSymbol(element) is IPropertySymbol =>
                element.Expression,
            _ => null
        };
        if (receiver is null)
        {
            return DeconstructionTargetKind.Unknown;
        }

        if (SpilledArguments.SelectsByReference(receiver, model))
        {
            return DeconstructionTargetKind.SetterOfReference;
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
