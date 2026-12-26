using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Decides whether the CPU state machine selects an assignment target that is an element of a span variable again after
/// a split when the statement also writes that variable: <c>(s[(s = r).Length - 1], x) = (Shuffle(5), 1)</c>.
/// </summary>
/// <remarks>
/// [WHY] C# calls the indexer on the variable once the index has run, before a later target and the value. The frame
/// keeps no span, so the state machine selects the element after the split and the variable has to hold the same span
/// then. A by-value parameter gets the argument of the call again at every resume, so a write before a split is lost,
/// while a write through a <c>ref</c> parameter stays. A write of a <c>ref</c> parameter in the value or before a split
/// of a later target selects the element of the new span in either place, and only a kernel on stacks keeps the old
/// one.
/// </remarks>
internal static class SpanTargetRewrites
{
    // The variable that holds the span
    private enum SpanVariable
    {
        // A by-value parameter, a local, or a field of one
        Value,

        // A ref parameter, a ref local, or a field of anything else
        Reference
    }

    /// <summary>
    /// Whether the target <paramref name="element"/> is selected again after the split, its index in a temporary;
    /// otherwise it stays where it stands, with every target after it, and its index runs after the split too.
    /// </summary>
    /// <param name="element">An element of a span that a variable holds.</param>
    /// <param name="laterTargets">The targets after it in the same deconstruction.</param>
    /// <param name="values">The value, or the elements of its tuple literal.</param>
    /// <param name="model">The semantic model of the element.</param>
    public static bool IsSelectedAgain(IPropertyReferenceOperation element,
        ImmutableArray<ExpressionSyntax> laterTargets, ImmutableArray<ExpressionSyntax> values, SemanticModel model)
    {
        if (element.Instance is not { Syntax: ExpressionSyntax receiver } span)
        {
            return false;
        }

        var isValue = Classify(span) == SpanVariable.Value;
        foreach (var argument in element.Arguments)
        {
            // The write has to run after the last split, together with the selection
            if (isValue && argument.Value.Syntax is ExpressionSyntax index && Writes(index, receiver, span, model))
            {
                return false;
            }
        }

        if (!laterTargets
            .AsStackEnumerable()
            .Any((receiver, span, model), static (target, s) => Writes(target, s.receiver, s.span, s.model)))
        {
            return true;
        }

        // Selected in place, before the later target writes the variable. When the value sees that write, the target
        // runs before the split, which takes the write back before the element is selected
        return isValue &&
               !laterTargets
                   .AsStackEnumerable()
                   .Any((span, model), static (target, s) => WritesBeforeItsSplit(target, s.span, s.model)) &&
               ReadsBeforeASplit(values, span, model);
    }

    /// <summary>
    /// Whether <paramref name="value"/>, an element of the value, writes the variable of <paramref name="element"/>,
    /// which keeps the write across a split. [WHY] Such an element stays in the statement: in front of it, it would run
    /// before the target is selected.
    /// </summary>
    public static bool KeepsWriteOf(ExpressionSyntax value, IPropertyReferenceOperation element, SemanticModel model) =>
        element.Instance is { } span && Classify(span) != SpanVariable.Value &&
        WritesByName(value, span, int.MaxValue, model);

    private static SpanVariable Classify(IOperation span) => span switch
    {
        IParenthesizedOperation parenthesized => Classify(parenthesized.Operand),
        ILocalReferenceOperation local => local.Local.IsRef ? SpanVariable.Reference : SpanVariable.Value,
        IParameterReferenceOperation parameter =>
            parameter.Parameter.RefKind == RefKind.None ? SpanVariable.Value : SpanVariable.Reference,
        IFieldReferenceOperation { Instance: { } instance } when Classify(instance) == SpanVariable.Value =>
            SpanVariable.Value,
        _ => SpanVariable.Reference
    };

    // Whether the value names the variable before a split that every thread reaches. [WHY] A split on one branch does
    // not take the write back where the other branch runs
    private static bool ReadsBeforeASplit(ImmutableArray<ExpressionSyntax> values, IOperation span, SemanticModel model)
    {
        var reads = false;
        foreach (var value in values)
        {
            if (model.GetOperation(value.UnwrapParenthesesAndNullForgiving()) is not { } root)
            {
                return false;
            }

            var end = FindCertainSplitEnd(root, model);
            foreach (var operation in root.DescendantsAndSelf())
            {
                reads |= (end < 0 || operation.Syntax.Span.End <= end) && IsSameLocation(operation, span);
            }

            if (end >= 0)
            {
                return reads;
            }
        }

        return false;
    }

    private static bool WritesBeforeItsSplit(ExpressionSyntax expression, IOperation span, SemanticModel model) =>
        WritesByName(expression, span, FindLastSplitEnd(expression, model), model);

    // The position in the source where the last split of the expression ends, or -1 when it holds none
    private static int FindLastSplitEnd(ExpressionSyntax expression, SemanticModel model)
    {
        var end = -1;
        if (model.GetOperation(expression.UnwrapParenthesesAndNullForgiving()) is { } root)
        {
            foreach (var operation in root.DescendantsAndSelf())
            {
                if (IsSplit(operation, model))
                {
                    end = Math.Max(end, operation.Syntax.Span.End);
                }
            }
        }

        return end;
    }

    // The position in the source where the first split that every thread reaches when it evaluates root ends, or -1
    private static int FindCertainSplitEnd(IOperation root, SemanticModel model)
    {
        foreach (var operation in root.DescendantsAndSelf())
        {
            if (IsSplit(operation, model) && IsCertain(operation, root))
            {
                return operation.Syntax.Span.End;
            }
        }

        return -1;
    }

    // Only the CPU paths are lowered
    private static bool IsSplit(IOperation operation, SemanticModel model) =>
        operation is IInvocationOperation call &&
        FrameUnholdableSplitContexts.IsSplit(call, model, buildsCpuPaths: true);

    // Whether no operator between the two may skip the operation: only the first operand of one that chooses always
    // runs
    private static bool IsCertain(IOperation operation, IOperation root)
    {
        for (var child = operation; child != root && child.Parent is { } parent; child = parent)
        {
            var first = parent switch
            {
                IConditionalOperation conditional => conditional.Condition,
                IBinaryOperation
                {
                    OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr
                } binary => binary.LeftOperand,
                ICoalesceOperation coalesce => coalesce.Value,
                ICoalesceAssignmentOperation coalesce => coalesce.Target,
                IConditionalAccessOperation access => access.Operation,
                ISwitchExpressionOperation choice => choice.Value,
                ISwitchExpressionArmOperation => null,
                _ => child
            };
            if (first != child)
            {
                return false;
            }
        }

        return true;
    }

    // Whether the expression writes the variable by its own name up to the position in the source. [WHY] A write that
    // ends after a split runs after it: (s = Next(Shuffle(x))) assigns once the shuffle has given its value
    private static bool WritesByName(ExpressionSyntax expression, IOperation span, int position, SemanticModel model)
    {
        if (model.GetOperation(expression.UnwrapParenthesesAndNullForgiving()) is not { } root)
        {
            return false;
        }

        foreach (var operation in root.DescendantsAndSelf())
        {
            var writes = operation switch
            {
                IAssignmentOperation assignment =>
                    assignment.Syntax.Span.End <= position && Names(assignment.Target, span),
                IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out, Parent: { } call } argument =>
                    call.Syntax.Span.End <= position && Names(argument.Value, span),
                // A member of a ref struct that holds the span; a member of the span itself writes no span variable
                IInvocationOperation { TargetMethod.IsReadOnly: false, Instance: { } receiver } =>
                    operation.Syntax.Span.End <= position && !IsSameLocation(receiver, span) && Names(receiver, span),
                _ => false
            };
            if (writes)
            {
                return true;
            }
        }

        return false;
    }

    // Whether the location is the variable of the span or a struct that holds it
    private static bool Names(IOperation location, IOperation span)
    {
        for (var part = span; part != null; part = (Unwrap(part) as IFieldReferenceOperation)?.Instance)
        {
            if (IsSameLocation(location, part))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSameLocation(IOperation? left, IOperation? right) =>
        (Unwrap(left), Unwrap(right)) switch
        {
            (ILocalReferenceOperation a, ILocalReferenceOperation b) => a.Local.IsEqualTo(b.Local),
            (IParameterReferenceOperation a, IParameterReferenceOperation b) => a.Parameter.IsEqualTo(b.Parameter),
            (IInstanceReferenceOperation, IInstanceReferenceOperation) => true,
            (IFieldReferenceOperation a, IFieldReferenceOperation b) =>
                a.Field.IsEqualTo(b.Field) && IsSameLocation(a.Instance, b.Instance),
            _ => false
        };

    private static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IParenthesizedOperation parenthesized)
        {
            operation = parenthesized.Operand;
        }

        return operation;
    }

    private static bool Writes(ExpressionSyntax expression, ExpressionSyntax receiver, IOperation span,
        SemanticModel model)
    {
        var variable = ExpressionEffects.RootOf(receiver, model);
        return variable.Memory
            ? MayWriteRefStruct(expression, span.Type, model)
            : ExpressionEffects.Of(expression, model).Writes.Overlaps(variable);
    }

    // Whether the expression may write a variable of the span type that has another name (a ref parameter). [WHY] No
    // array, static field, class or shared memory holds a ref struct, so a write to an element or a field writes no
    // span: only an assignment of the type, a ref or out argument that names it, or a pointer to it does, or the same
    // with a ref struct of the user, which may hold the span, and a member of one that may write its own fields. The
    // ref span of a kernel is one variable of all its threads, but every thread runs the value up to the same split, so
    // what another thread writes there stands in the expression too
    private static bool MayWriteRefStruct(ExpressionSyntax expression, ITypeSymbol? span, SemanticModel model)
    {
        if (model.GetOperation(expression.UnwrapParenthesesAndNullForgiving()) is not { } root)
        {
            return true;
        }

        foreach (var operation in root.DescendantsAndSelf())
        {
            var writes = operation switch
            {
                // The fields that an object initializer sets belong to the new value
                IAssignmentOperation assignment =>
                    assignment.Target is not IFieldReferenceOperation
                    {
                        Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ImplicitReceiver }
                    } &&
                    MayHoldSpan(assignment.Target.Type, span),
                IArgumentOperation argument => argument.Value.Type is IPointerTypeSymbol pointer
                    ? MayHoldSpan(pointer.PointedAtType, span)
                    : argument.Parameter is not
                      {
                          RefKind: RefKind.None or RefKind.In or RefKind.RefReadOnlyParameter
                      } &&
                      MayHoldSpan(argument.Value.Type, span),
                IInvocationOperation { TargetMethod.IsReadOnly: false, Instance.Type: { } receiver } =>
                    IsUserRefStruct(receiver),
                IPropertyReferenceOperation { Instance.Type: { } receiver } => IsUserRefStruct(receiver),
                _ => false
            };
            if (writes)
            {
                return true;
            }
        }

        return false;
    }

    private static bool MayHoldSpan(ITypeSymbol? type, ITypeSymbol? span) =>
        type != null && (SymbolEqualityComparer.Default.Equals(type, span) || IsUserRefStruct(type));

    private static bool IsUserRefStruct(ITypeSymbol type) =>
        type is INamedTypeSymbol { IsRefLikeType: true } named && EmittedUserTypes.IsEmittedUserType(named);
}
