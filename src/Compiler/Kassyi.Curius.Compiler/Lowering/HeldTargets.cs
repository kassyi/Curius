using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>The first target that the state machine leaves in the statement, with every target after it.</summary>
/// <param name="Index">
/// Its index in <see cref="DeconstructionTargets.Leaves(AssignmentExpressionSyntax)"/>, or the number of targets when
/// there is none.
/// </param>
/// <param name="BindsArguments">
/// Whether the arguments of the call that selects it (the receiver of a property) are evaluated in front of the
/// statement all the same: the call alone stays.
/// </param>
internal readonly record struct HeldTarget(int Index, bool BindsArguments);

/// <summary>
/// Finds the targets of an assignment that <see cref="SplitAssignmentBinder"/> cannot bind before a split on the state
/// machine, whose frame holds no reference and no span.
/// </summary>
/// <remarks>
/// [WHY] The binder evaluates what selects a target in front of the statement, where the splits go too, unless a target
/// before it is held: that would run before a selection that C# makes first.
/// </remarks>
internal static class HeldTargets
{
    // What runs after one target of an assignment: the later targets of a deconstruction and the value (or the elements
    // of its tuple literal)
    private readonly record struct TargetPlace(
        IAssignmentOperation Assignment,
        IOperation Target,
        ImmutableArray<ExpressionSyntax> LaterTargets,
        ImmutableArray<ExpressionSyntax> Values,
        SemanticModel Model)
    {
        public ImmutableArray<ExpressionSyntax> Following => LaterTargets.AddRange(Values);

        public bool SelectsByReference(IOperation? operation) =>
            FrameUnholdableSplitContexts.SelectsVariableByReference(operation,
                new FrameUnholdableSplitContexts.TargetScope(Assignment, Target.Syntax as ExpressionSyntax, Following,
                    Model));
    }

    /// <summary>
    /// The first target of <paramref name="assignment"/> that the state machine leaves where it stands;
    /// <see langword="null"/> when the assignment maps to no assignment of the source.
    /// </summary>
    /// <param name="assignment">An assignment of the source, or one of a lowered tree that maps to it.</param>
    /// <param name="model">A semantic model of the compilation.</param>
    public static HeldTarget? FindFirst(AssignmentExpressionSyntax assignment, SemanticModel model)
    {
        if (!TryGetSource(assignment, model, out var operation, out var sourceModel))
        {
            return null;
        }

        var targets = CollectTargets(operation.Target);
        if (targets.Length != DeconstructionTargets.Leaves(assignment).Length)
        {
            return null;
        }

        var values = GetValues(operation, sourceModel);
        for (var i = 0; i < targets.Length; i++)
        {
            var laterTargets = ImmutableArray.CreateBuilder<ExpressionSyntax>(targets.Length - i);
            for (var later = i + 1; later < targets.Length; later++)
            {
                if (targets[later].Syntax is ExpressionSyntax target)
                {
                    laterTargets.Add(target);
                }
            }

            var place = new TargetPlace(operation, targets[i], laterTargets.ToImmutable(), values, sourceModel);
            if (IsHeld(place))
            {
                return new HeldTarget(i,
                    FindSelection(targets[i]) is { } selection && BindsArguments(selection, place));
            }
        }

        return new HeldTarget(targets.Length, BindsArguments: false);
    }

    /// <summary>
    /// The index of the first element of the tuple literal that <paramref name="assignment"/> deconstructs
    /// (<see cref="DeconstructionTargets.Elements"/>) which the state machine leaves in the statement, with every
    /// element after it; <see cref="int.MaxValue"/> when there is none.
    /// </summary>
    /// <remarks>
    /// [WHY] An element in a temporary runs in front of the statement, so before what the targets still evaluate there:
    /// a held target and those after it, or the element of a span variable that is selected again
    /// (<see cref="SpanTargetRewrites.KeepsWriteOf"/>). C# runs the element after them, so it moves only when neither
    /// sees what the other writes and not both may throw. The order of a write and an exception is not kept: leaving a
    /// write in place for it would run the write after a later split.
    /// </remarks>
    /// <param name="assignment">An assignment of the source, or one of a lowered tree that maps to it.</param>
    /// <param name="model">A semantic model of the compilation.</param>
    public static int FindFirstElementInPlace(AssignmentExpressionSyntax assignment, SemanticModel model)
    {
        if (!TryGetSource(assignment, model, out var operation, out var sourceModel))
        {
            return int.MaxValue;
        }

        var elements = operation.Syntax is AssignmentExpressionSyntax source
            ? DeconstructionTargets.Elements(source.Right)
            : ImmutableArray<ExpressionSyntax>.Empty;
        var first = int.MaxValue;
        var targets = CollectTargets(operation.Target);
        var held = FindFirst(assignment, model) ?? new HeldTarget(0, BindsArguments: false);
        for (var i = 0; i < targets.Length; i++)
        {
            // [WHY] A target that declares its variables, var (x, y) or the var x of (var x, y), evaluates nothing where
            // it stands, and no element can read what it declares (DeconstructionTargets.LeavesOfTarget has no leaf for
            // it either)
            if (i >= held.Index && targets[i] is not IDeclarationExpressionOperation)
            {
                var effects = EffectsInPlace(targets[i], held.BindsArguments && i == held.Index, sourceModel);
                var index = elements
                    .AsStackEnumerable()
                    .IndexOf((effects, sourceModel),
                        static (value, s) => MustPrecede(s.effects, ExpressionEffects.Of(value, s.sourceModel)));
                first = index < 0 ? first : Math.Min(first, index);
            }

            if (FindSpanElement(targets[i]) is { } element)
            {
                var index = elements
                    .AsStackEnumerable()
                    .IndexOf((element, sourceModel),
                        static (value, s) => SpanTargetRewrites.KeepsWriteOf(value, s.element, s.sourceModel));
                first = index < 0 ? first : Math.Min(first, index);
            }
        }

        return first;
    }

    private static bool MustPrecede(in ExpressionEffects target, in ExpressionEffects element) =>
        target.DataInterferesWith(element) || (target.MayThrow && element.MayThrow);

    // What a target that stays in the statement evaluates there: all of it, or the call that selects it and the indices
    // around the call when the arguments are in temporaries
    private static ExpressionEffects EffectsInPlace(IOperation target, bool bindsArguments, SemanticModel model)
    {
        if (!bindsArguments || FindSelection(target) is not { } selection)
        {
            var unknown = default(VariableSet);
            unknown.AddUnknown();
            return target.Syntax is ExpressionSyntax location
                ? ExpressionEffects.OfAssignmentTarget(location, model)
                : new ExpressionEffects(unknown, unknown);
        }

        var (method, instance, arguments) = selection switch
        {
            IInvocationOperation call => (call.TargetMethod, call.Instance, call.Arguments),
            IPropertyReferenceOperation { Property.GetMethod: { } getter } property =>
                (getter, property.Instance, property.Arguments),
            _ => throw new InvalidOperationException($"A selection of kind {selection.Kind} binds no arguments.")
        };
        var effects = AddVariable(ExpressionEffects.OfCall(method, referenceArgument: null, model), instance);
        foreach (var argument in arguments)
        {
            if (argument.Parameter is { RefKind: not RefKind.None })
            {
                effects = AddVariable(effects, argument.Value);
            }
        }

        foreach (var index in IndicesAround(selection))
        {
            effects = effects.Union(ExpressionEffects.Of(index, model));
        }

        return effects;

        // A variable that the call may read and write
        ExpressionEffects AddVariable(in ExpressionEffects current, IOperation? variable)
        {
            if (variable?.Syntax is not ExpressionSyntax location)
            {
                return current;
            }

            var root = ExpressionEffects.RootOf(location, model);
            return current.Union(new ExpressionEffects(root, root));
        }
    }

    // The indices around a selection that belong to its target: C# evaluates them after it
    private static ImmutableArray<ExpressionSyntax> IndicesAround(IOperation selection)
    {
        var indices = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        for (var parent = selection.Parent; parent is not (null or IAssignmentOperation or ITupleOperation);
             parent = parent.Parent)
        {
            if (parent.Syntax is ElementAccessExpressionSyntax element)
            {
                foreach (var index in element.ArgumentList.Arguments)
                {
                    indices.Add(index.Expression);
                }
            }
        }

        return indices.ToImmutable();
    }

    private static bool TryGetSource(AssignmentExpressionSyntax assignment, SemanticModel model,
        [NotNullWhen(true)] out IAssignmentOperation? operation, out SemanticModel sourceModel)
    {
        operation = model.TryGetOriginalNode(assignment, out var original, out sourceModel) &&
                    original is AssignmentExpressionSyntax source
            ? sourceModel.GetOperation(source) as IAssignmentOperation
            : null;
        return operation != null;
    }

    // Whether the state machine can neither bind the target before what follows it nor evaluate it after that with the
    // same result
    private static bool IsHeld(in TargetPlace place) =>
        (place.SelectsByReference(place.Target) && !IsSelectedAgain(place)) || IsHeldSpanElement(place);

    // Whether the target may be selected once more after the split: a call that names a variable by its arguments
    // alone, Slot(a, i), gives the same one there once the arguments are in temporaries
    private static bool IsSelectedAgain(in TargetPlace place) =>
        FindSelection(place.Target) is IInvocationOperation { Instance: null } call &&
        ReferenceSelection.NamesByArguments(call.TargetMethod, place.Model.Compilation) &&
        BindsArguments(call, place);

    // [WHY] The binder binds the index of a span element, but no temporary keeps the span across a split: the element
    // is selected again after it. SpanTargetRewrites says where that gives the element that C# selects. A span that a
    // call selects by reference is selected again too
    private static bool IsHeldSpanElement(in TargetPlace place) =>
        FindSpanElement(place.Target) is { } element &&
        (place.SelectsByReference(element.Instance) ||
         !SpanTargetRewrites.IsSelectedAgain(element, place.LaterTargets, place.Values, place.Model));

    // The first operation of the target that selects a variable by reference: a call, a property or an indexer of the
    // user or a ref conditional. Null for an element of a span variable
    private static IOperation? FindSelection(IOperation? target) => target switch
    {
        IParenthesizedOperation parenthesized => FindSelection(parenthesized.Operand),
        IConditionalOperation { IsRef: true } => target,
        IInvocationOperation call =>
            FindSelection(call.Instance) ?? (call.TargetMethod.RefKind == RefKind.None ? null : call),
        IPropertyReferenceOperation property =>
            FindSelection(property.Instance) ??
            (property.Property.RefKind == RefKind.None || FindSpanElement(property) == property ? null : property),
        IFieldReferenceOperation field => FindSelection(field.Instance),
        IInlineArrayAccessOperation element => FindSelection(element.Instance),
        _ => null
    };

    // Whether the binder evaluates what the selection takes in front of the statement (LocationPartSpiller). [WHY] The
    // arguments are bound together or not at all, so the C# order holds among them. No temporary keeps a span or
    // another ref struct: one that a variable holds is read again after the split, so nothing may write it before
    private static bool BindsArguments(IOperation selection, in TargetPlace place)
    {
        var (instance, arguments) = selection switch
        {
            IInvocationOperation call => (call.Instance, call.Arguments),
            IPropertyReferenceOperation property => (property.Instance, property.Arguments),
            _ => (null, ImmutableArray<IArgumentOperation>.Empty)
        };
        if (selection is IConditionalOperation ||
            selection.Syntax is not ExpressionSyntax expression ||
            (instance is { IsImplicit: false } && !IsBoundLocation(instance, place.Model)))
        {
            return false;
        }

        foreach (var argument in arguments)
        {
            if (argument.ArgumentKind != ArgumentKind.Explicit || !IsBoundArgument(argument, place.Model))
            {
                return false;
            }
        }

        // What the statement evaluates after an argument: the later ones, the indices around the selection, which
        // belong to the target, the later targets and the value
        var written = ExpressionEffects.Of(expression, place.Model).Writes;
        foreach (var index in IndicesAround(selection))
        {
            written = written.Union(ExpressionEffects.Of(index, place.Model).Writes);
        }

        foreach (var following in place.Following)
        {
            written = written.Union(ExpressionEffects.Of(following, place.Model).Writes);
        }

        return expression.DescendantNodes()
            .AsStackEnumerable()
            .All((place.Model, Written: written), static (node, s) =>
                node is not IdentifierNameSyntax name ||
                s.Model.GetSymbol(name) is not (ILocalSymbol { Type.IsRefLikeType: true } or
                    IParameterSymbol { Type.IsRefLikeType: true }) ||
                !ExpressionEffects.Of(name, s.Model).Reads.Overlaps(s.Written));
    }

    private static bool IsBoundArgument(IArgumentOperation argument, SemanticModel model)
    {
        if (argument.Parameter is { RefKind: not RefKind.None })
        {
            return IsBoundLocation(argument.Value, model);
        }

        if (argument.Value.Type is not { IsRefLikeType: true })
        {
            return argument.Value.Type is { TypeKind: not (TypeKind.Delegate or TypeKind.FunctionPointer) };
        }

        return argument.Value is ILocalReferenceOperation or IParameterReferenceOperation;
    }

    private static bool IsBoundLocation(IOperation location, SemanticModel model) =>
        location.Syntax is ExpressionSyntax syntax and not DeclarationExpressionSyntax &&
        LocationPartSpiller.HasParts(syntax) != null && !SpilledArguments.IsReselectedLocation(syntax, model);

    // The element of a span variable that the target is, or that it names a member of
    private static IPropertyReferenceOperation? FindSpanElement(IOperation? target) => target switch
    {
        IParenthesizedOperation parenthesized => FindSpanElement(parenthesized.Operand),
        IPropertyReferenceOperation
        {
            Property.RefKind: not RefKind.None, Instance: { Type.IsRefLikeType: true } span
        } element when span.IsVariable() => element,
        IPropertyReferenceOperation { Property.RefKind: RefKind.None } property => FindSpanElement(property.Instance),
        IFieldReferenceOperation field => FindSpanElement(field.Instance),
        IInlineArrayAccessOperation inlineArray => FindSpanElement(inlineArray.Instance),
        _ => null
    };

    // The targets of a deconstruction in the order C# evaluates them, or the one target of another assignment
    private static ImmutableArray<IOperation> CollectTargets(IOperation target)
    {
        var targets = ImmutableArray.CreateBuilder<IOperation>();
        Collect(target, targets);
        return targets.ToImmutable();

        static void Collect(IOperation target, ImmutableArray<IOperation>.Builder targets)
        {
            switch (target)
            {
                case ITupleOperation tuple:
                    foreach (var element in tuple.Elements)
                    {
                        Collect(element, targets);
                    }

                    break;
                case IParenthesizedOperation { Operand: ITupleOperation nested }:
                    Collect(nested, targets);
                    break;
                default:
                    targets.Add(target);
                    break;
            }
        }
    }

    private static ImmutableArray<ExpressionSyntax> GetValues(IAssignmentOperation assignment, SemanticModel model)
    {
        var values = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        if (assignment.Value.Syntax is ExpressionSyntax value)
        {
            AddValue(values, value, model);
        }

        return values.ToImmutable();
    }

    // [WHY] A tuple literal evaluates its elements from left to right and raises nothing itself (ExpressionTraps has no
    // ITupleOperation, so the whole literal would count as an operation that may throw): its elements are the operands.
    // A literal that a user-defined conversion turns into another type stays whole
    private static void AddValue(ImmutableArray<ExpressionSyntax>.Builder values, ExpressionSyntax value,
        SemanticModel model)
    {
        if (value.UnwrapParenthesesAndNullForgiving() is TupleExpressionSyntax tuple &&
            model.GetOperation(tuple) is ITupleOperation &&
            !model.GetConversion(tuple).IsUserDefined)
        {
            foreach (var argument in tuple.Arguments)
            {
                AddValue(values, argument.Expression, model);
            }

            return;
        }

        values.Add(value);
    }
}
