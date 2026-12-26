using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Ir.Splitting;

/// <summary>
/// The parts of a location that <see cref="IrSpillPlanner"/> evaluates before a split: a location is not copied, so
/// what selects it is (Roslyn's <c>SpillSequenceSpiller</c> spills the same parts of an assignment target).
/// </summary>
/// <remarks>
/// An element C# selects before the split is also evaluated once for its checks there (<see cref="IrSpillCheck"/>), so
/// that an index out of range or a null array throws before the split, as Roslyn evaluates the receiver of
/// <c>a[i].F = await x</c> and <c>a[i].M(await x)</c> once for its exceptions. Only an array element that is the target
/// of a simple assignment, which C# checks when it stores the value, and the target of a compound assignment, which
/// its read checks, get none (<see cref="IrLocationCheck"/>).
/// <para>
/// A location that cannot be rebuilt from parts (a reference returned by a call, a property or an indexer, an inline
/// array element) is selected once into a reference on a stack (<see cref="IrSpillReference"/>), as Roslyn's
/// <c>SpillSequenceSpiller</c> spills such a location by reference. The frame of the state machine keeps the operands and
/// selects the variable again after the split when they alone determine it (<see cref="StableSelection"/>), and the
/// address of a variable in the memory of the launch or in an array (<see cref="LaunchMemoryReferences"/>); a split
/// inside such a location (<c>ref Slot(a, Reduce())</c>) runs first, as an operand of the selection. Any other location
/// leaves the statement to the syntax passes (<see cref="IrSpillFallback.LocationNotRebuildable"/>).
/// </para>
/// <para>
/// On a stack, a span element selected before a split is bound into a reference where C# calls the span indexer, after
/// its receiver and indices, so an operand after it that assigns the span does not move the element; the frame keeps
/// its check. A ref local or a ref parameter that the statement rebinds (<c>r = ref other</c>) is bound into a
/// reference to the variable it refers to on a stack in the same way.
/// </para>
/// </remarks>
internal static class IrLocationSpills
{
    /// <summary>
    /// Plans the parts of <paramref name="location"/>, evaluated before a split: the array (unless it is a stack array)
    /// and the index of an element, the receiver of a field, the receiver and the indices of a span element; a variable
    /// has none. An element is then checked where <paramref name="check"/> says, except a span element on a stack,
    /// which is kept as a reference. A location that a call, a property or an inline array element selects, and a ref
    /// local or ref parameter that the statement rebinds, are kept as a reference on a stack; any other location
    /// falls back (<see cref="IrSpillFallback.LocationNotRebuildable"/>).
    /// </summary>
    public static void PlanParts(IrSpillPlanner planner, IrExpression location, in IrSpillContext context,
        ImmutableArray<IrSpillStep>.Builder steps, IrLocationCheck check = IrLocationCheck.WhereSelected)
    {
        // A receiver is selected where its member is, whatever the member's own check
        var receiverCheck = check == IrLocationCheck.ByRead ? IrLocationCheck.ByRead : IrLocationCheck.WhereSelected;
        switch (location)
        {
            case IrVariableReference
                {
                    Variable: { RefKind: RefKind.Ref or RefKind.RefReadOnly or RefKind.In
                        or RefKind.RefReadOnlyParameter, Kind: not IrVariableKind.This } variable
                } reference when planner.Form == IrSpillForm.Stack && planner.Rebinds(variable):
                // [WHY] C# fixes the variable a ref local or a ref parameter refers to where it evaluates the location,
                // before the operands after it, so an operand that rebinds it (`r = ref other`) does not move the
                // store (#2735). Without a rebinding in the statement the referent cannot change, and the variable
                // stays in place
                KeepReference(reference, context, steps);
                return;
            case IrVariableReference or IrDiscard or IrFieldReference { Receiver: null }:
                return;
            case IrElementReference element:
                PlanElement(planner, element, context, check, steps);
                return;
            case IrFieldReference { Receiver: { } receiver }:
                PlanFieldReceiver(planner, receiver, context, receiverCheck, steps);
                return;
            case IrPropertyReference { Property.IsIndexer: true, Receiver: { Type.IsRefLikeType: true } receiver } element
                when planner.Form == IrSpillForm.Frame && IsSelectedSpan(receiver) &&
                     StaysInLaunchMemory(planner, element):
                // [WHY] The frame cannot keep a span that a call returns or a field of a variable holds, only the address
                // of its element
                PlanSplitsOfSelection(planner, element, steps);
                KeepReference(element, context, steps);
                return;
            case IrPropertyReference { Property.IsIndexer: true, Receiver: { Type.IsRefLikeType: true } receiver }
                property:
                PlanSpanElement(planner, property, receiver, context, check, receiverCheck, steps);
                return;
            case var reference when planner.Form == IrSpillForm.Stack && IsReferenceToKeep(reference) &&
                                    !planner.Holds(reference):
                // [WHY] A stack keeps a reference across the split (Roslyn's SpillSequenceSpiller spills such a
                // location by reference): the location is selected once, where C# selects it, and read or written
                // after the split
                KeepReference(reference, context, steps);
                return;
            case IrConditional { IsRef: true } conditional
                when planner.Form == IrSpillForm.Frame && check == IrLocationCheck.WhereSelected &&
                     !planner.Holds(conditional.WhenTrue) && !planner.Holds(conditional.WhenFalse) &&
                     StaysSelected(planner, conditional.WhenTrue, context) &&
                     StaysSelected(planner, conditional.WhenFalse, context):
                // [WHY] The condition is evaluated once and the branches name the same variables after the split, so
                // the selection runs again after it; C# checks an element that a branch names where it selects it,
                // before the operands after it
                PlanIndex(planner, conditional.Condition, context, steps);
                AddCheck(conditional, SelectsTheSamePlace(planner, conditional.WhenTrue, context) &&
                                      SelectsTheSamePlace(planner, conditional.WhenFalse, context), steps);
                return;
            case IrCall { Receiver: var receiver, Method: var function } call
                when IsDeterminedByOperands(planner, call, function):
                PlanDeterminedSelection(planner, receiver, call.Arguments, context, steps);
                return;
            case IrPropertyReference { Receiver: var receiver, Property.GetMethod: { } getter } property
                when IsDeterminedByOperands(planner, property, getter):
                PlanDeterminedSelection(planner, receiver, property.Arguments, context, steps);
                return;
            case var reference when planner.Form == IrSpillForm.Frame && StaysInLaunchMemory(planner, reference):
                // [WHY] The variable lies in memory that no resume moves, so the frame keeps its address: the location
                // is selected once, where C# selects it, as on a stack
                PlanSplitsOfSelection(planner, reference, steps);
                KeepReference(reference, context, steps);
                return;
            default:
                planner.Fail(IrSpillFallback.LocationNotRebuildable);
                return;
        }
    }

    // [WHY] C# evaluates the operands of a selection, then selects, then evaluates the operands after it. A split among
    // the first ones comes before the reference is taken. A ref conditional holds one in its condition only
    // (LaunchMemoryReferences)
    private static void PlanSplitsOfSelection(IrSpillPlanner planner, IrExpression selection,
        ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (selection is IrConditional conditional)
        {
            planner.PlanValue(conditional.Condition, steps);
        }
        else
        {
            planner.PlanValue(selection, steps);
        }
    }

    private static void PlanElement(IrSpillPlanner planner, IrElementReference element, in IrSpillContext context,
        IrLocationCheck check, ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (!IrStayInPlace.IsStackArray(element.Receiver))
        {
            // [WHY] The index runs after the array and before the split: a write of the index to the array must not
            // move the array the element is of
            var index = IrStayInPlace.EffectsOf(element.Index, planner.Compilation);
            planner.PlanValueBefore(element.Receiver, context.BeforeLaterParts(index), steps);
        }

        PlanIndex(planner, element.Index, context, steps);
        AddCheck(element, check == IrLocationCheck.WhereSelected, steps);
    }

    // Whether receiver is neither a span variable, which the indexer names again after the split, nor a span over an array,
    // which is made again from the array (PlanSpan)
    private static bool IsSelectedSpan(IrExpression receiver)
    {
        var place = IrStayInPlace.WithoutBuiltInImplicitConversions(receiver);
        return place is not IrVariableReference && !SpansArray(place);
    }

    // Whether the frame can keep the address of what location selects (LaunchMemoryReferences, the rule of CURI0062)
    private static bool StaysInLaunchMemory(IrSpillPlanner planner, IrExpression location)
    {
        if (!IsReferenceToKeep(location) && location is not IrConditional { IsRef: true })
        {
            return false;
        }

        var model = planner.Compilation.GetCachedSemanticModel(planner.Tree);
        return planner.Tree.GetRoot().FindNode(location.Source.Span, getInnermostNodeForTie: true) is
                   ExpressionSyntax syntax &&
               LaunchMemoryReferences.Contains(
                   model.GetSafeOperation(syntax.UnwrapParenthesesAndNullForgiving()), model);
    }

    // [WHY] A function whose arguments and receiver alone determine its result names the same variable when it is called
    // again with their values, so those are what is kept
    private static bool IsDeterminedByOperands(IrSpillPlanner planner, IrExpression selection, IMethodSymbol function) =>
        planner.Form == IrSpillForm.Frame && IsReferenceToKeep(selection) &&
        ArgumentDeterminedFunctions.Contains(function, planner.Compilation);

    // [WHY] No check of the selected element before the split: C# reads nothing there, and the read of a check would race
    // with a write of another thread. An element that does not exist throws after the split
    private static void PlanDeterminedSelection(IrSpillPlanner planner, IrExpression? receiver,
        ImmutableArray<IrArgument> arguments, in IrSpillContext context, ImmutableArray<IrSpillStep>.Builder steps)
    {
        var operands = IrOperandLists.Of(null, arguments);
        var effects = IrOperandLists.EffectsOf(operands, planner.Compilation);
        if (receiver is not null)
        {
            planner.PlanBefore(receiver, context.BeforeLaterParts(IrOperandLists.Union(effects, 0, effects.Length)),
                steps, IrLocationCheck.AtStore);
        }

        for (var index = 0; index < operands.Length; index++)
        {
            var part = context.BeforeLaterParts(IrOperandLists.Union(effects, index + 1, effects.Length));
            if (operands[index].Type.IsSpanOrReadOnlySpan())
            {
                PlanSpan(planner, operands[index], part, steps);
            }
            else
            {
                planner.PlanBefore(operands[index], part, steps);
            }
        }

        // [WHY] A struct variable is passed by address, so the member reads its fields after the arguments. The member
        // writes nothing, so a copy gives the same
        if (receiver is { Category: not IrCategory.Value } &&
            !IrStayInPlace.Stays(receiver, context.Others, context.Later, planner.Compilation))
        {
            steps.Add(new IrSpillValue(receiver, context.Role, context.ForcedByConditional));
        }
    }

    // A span over an array, or a part of one, is made again after the split from the array and the positions, which are
    // evaluated once. Any other span cannot be kept (PlanValueBefore)
    private static void PlanSpan(IrSpillPlanner planner, IrExpression span, in IrSpillContext context,
        ImmutableArray<IrSpillStep>.Builder steps)
    {
        switch (span)
        {
            case IrConversion { Operand: { Type: IArrayTypeSymbol } array } when planner.Form == IrSpillForm.Frame:
                planner.PlanValueBefore(array, context, steps);
                return;
            case IrConversion { Operand: { } operand }
                when planner.Form == IrSpillForm.Frame && operand.Type.IsSpanOrReadOnlySpan():
                PlanSpan(planner, operand, context, steps);
                return;
            case IrCall call when planner.Form == IrSpillForm.Frame && SpansArray(call):
                var operands = IrOperandLists.Of(call.Receiver, call.Arguments);
                var effects = IrOperandLists.EffectsOf(operands, planner.Compilation);
                for (var index = 0; index < operands.Length; index++)
                {
                    var part = context.BeforeLaterParts(IrOperandLists.Union(effects, index + 1, effects.Length));
                    PlanSpan(planner, operands[index], part, steps);
                }

                return;
            default:
                planner.PlanValueBefore(span, context, steps);
                return;
        }
    }

    // <array>.AsSpan(...), and <such a span>.Slice(...)
    private static bool SpansArray(IrExpression span) => span switch
    {
        IrConversion { Operand: { } operand } => operand.Type is IArrayTypeSymbol || SpansArray(operand),
        IrCall call => SpanWriteClassifier.ClassifyMethod(call.Method) switch
        {
            SpanMemberKind.AsSpan0 or SpanMemberKind.AsSpan1 or SpanMemberKind.AsSpan2 =>
                call is { Receiver: null, Arguments: [{ Value.Type: IArrayTypeSymbol }, ..] },
            SpanMemberKind.Slice1 or SpanMemberKind.Slice2 => call.Receiver is { } whole && SpansArray(whole),
            _ => false
        },
        _ => false
    };

    private static void PlanFieldReceiver(IrSpillPlanner planner, IrExpression receiver, in IrSpillContext context,
        IrLocationCheck receiverCheck, ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (IsStructValue(receiver))
        {
            planner.Fail(IrSpillFallback.StructValueReceiverTarget);
            return;
        }

        planner.PlanBefore(receiver, context, steps, receiverCheck);
    }

    // [WHY] A span variable is the receiver of its indexer by address, so an index that assigns it moves the span the
    // element is of (C# reads the variable when it calls the indexer, after the index): the indices add nothing to what
    // the receiver must stay clear of, unlike the array of an element, which C# loads as a value before the index
    private static void PlanSpanElement(IrSpillPlanner planner, IrPropertyReference element, IrExpression receiver,
        in IrSpillContext context, IrLocationCheck check, IrLocationCheck receiverCheck,
        ImmutableArray<IrSpillStep>.Builder steps)
    {
        PlanIndexerReceiver(planner, receiver, context, receiverCheck, steps);
        foreach (var index in IrOperandLists.Of(null, element.Arguments))
        {
            PlanIndex(planner, index, context, steps);
        }

        PlanSelectedElement(planner, element, context, check, steps);
    }

    // [WHY] The kinds kept by reference (a ref local or ref parameter, what a call, a property or an indexer returns by
    // reference, an inline array element) read no field of the enclosing method, so the read-only test needs none
    private static void KeepReference(IrExpression reference, in IrSpillContext context,
        ImmutableArray<IrSpillStep>.Builder steps) =>
        steps.Add(new IrSpillReference(reference, context.Role,
            IrReadOnlyReceivers.IsReadOnlyVariable(reference, enclosing: null), context.ForcedByConditional));

    /// <summary>A location whose parts hold a split: its parts are operands like any other.</summary>
    public static void PlanHoldingSplit(IrSpillPlanner planner, IrExpression location,
        ImmutableArray<IrSpillStep>.Builder steps)
    {
        switch (location)
        {
            case IrElementReference element:
                planner.PlanOperands([element.Receiver, element.Index], IrSpillRole.TargetPart, steps);
                return;
            case IrFieldReference { Receiver: { } receiver } when IsStructValue(receiver):
                planner.Fail(IrSpillFallback.StructValueReceiverTarget);
                return;
            case IrFieldReference { Receiver: { } receiver }:
                planner.PlanOperands([receiver], IrSpillRole.TargetPart, steps);
                return;
            case IrPropertyReference { Property.IsIndexer: true, Receiver.Type.IsRefLikeType: true } property:
                planner.PlanOperands(IrOperandLists.Of(property.Receiver, property.Arguments), IrSpillRole.TargetPart,
                    steps, inPlaceReceiver: planner.VariableReceiverInPlace(property.Receiver));
                return;
            case IrCall { Receiver: null } call when planner.Form == IrSpillForm.Frame:
                // The function is called after the split, as C# calls it after its arguments
                planner.PlanOperands(IrOperandLists.Of(null, call.Arguments), IrSpillRole.TargetPart, steps);
                return;
            default:
                planner.Fail(IrSpillFallback.LocationNotRebuildable);
                return;
        }
    }

    /// <summary>
    /// How a stack reaches a variable that is the receiver of a call or an indexer, by the root of its access path
    /// (the variable, and the fields of structs below it): the one rule of every receiver and indexer target.
    /// </summary>
    /// <remarks>
    /// It decides where the span variable is read when the member is called, after the arguments of the call and the
    /// index of the indexer. The element itself is bound where C# selects it (<see cref="PlanSelectedElement"/>), so a
    /// value that assigns the span variable after it (<c>v[0] = (v = other).Length * Split()</c>) does not move the
    /// store. A receiver that a
    /// call returns by reference is not a variable here; Curius does not build a device function that returns a span by
    /// reference (CURI0004).
    /// </remarks>
    /// <param name="expression">The receiver, without built-in implicit conversions.</param>
    public static IrVariableTarget ClassifyVariableTarget(IrExpression expression) => expression switch
    {
        IrVariableReference reference => reference.Variable.RefKind == RefKind.None
            ? IrVariableTarget.InPlace
            : IrVariableTarget.ByReference,
        IrFieldReference { Field.IsStatic: false, Receiver: { Type.IsValueType: true } receiver } =>
            ClassifyVariableTarget(IrStayInPlace.WithoutBuiltInImplicitConversions(receiver)),
        _ => IrVariableTarget.NotAVariable
    };

    // [WHY] The span variable the indexer is of is read when the indexer is called, after the index: a variable stays
    // where it stands (its index may assign it), a ref local or a ref parameter is bound to its variable before the
    // index, so it is selected once into a reference; a receiver that is not a variable is a value, evaluated first
    private static void PlanIndexerReceiver(IrSpillPlanner planner, IrExpression receiver, in IrSpillContext context,
        IrLocationCheck receiverCheck, ImmutableArray<IrSpillStep>.Builder steps)
    {
        var place = IrStayInPlace.WithoutBuiltInImplicitConversions(receiver);
        var target = planner.Form == IrSpillForm.Stack && !planner.Holds(receiver)
            ? ClassifyVariableTarget(place)
            : IrVariableTarget.NotAVariable;
        if (target == IrVariableTarget.InPlace)
        {
            return;
        }

        if (target == IrVariableTarget.ByReference)
        {
            steps.Add(new IrSpillReference(receiver, context.Role,
                IrReadOnlyReceivers.IsReadOnlyVariable(place, enclosing: null), context.ForcedByConditional));
            return;
        }

        if (SpansArray(place))
        {
            PlanSpan(planner, place, context, steps);
            return;
        }

        planner.PlanBefore(receiver, context, steps, receiverCheck);
    }

    // [WHY] C# calls a ref-returning indexer (the span indexer) where it selects the element, after its receiver and
    // indices and before the operands after it, and stores or reads through the reference it returned: an operand
    // after it that assigns the span variable, the field that holds it or the span a ref local refers to does not
    // move the element (#2735). A stack keeps that reference across the split; the frame cannot, so it keeps the
    // check, and a span variable live across a split is CURI0039 there. An indexer that returns no reference is an
    // accessor that C# calls at the store (the setter) or at the read of a compound assignment: nothing is called
    // where it is selected, so it gets neither a reference nor a check
    private static void PlanSelectedElement(IrSpillPlanner planner, IrPropertyReference element,
        in IrSpillContext context, IrLocationCheck check, ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (!IsReferenceToKeep(element))
        {
            return;
        }

        if (planner.Form == IrSpillForm.Stack)
        {
            KeepReference(element, context, steps);
            return;
        }

        AddCheck(element, check != IrLocationCheck.ByRead, steps);
    }

    // A reference that no part of a location rebuilds: what a call, a property or an indexer returns by reference, and an
    // element of an inline array
    private static bool IsReferenceToKeep(IrExpression location) => location switch
    {
        IrCall { Method: { ReturnsByRef: true } or { ReturnsByRefReadonly: true } } => true,
        IrPropertyReference { Property: { ReturnsByRef: true } or { ReturnsByRefReadonly: true } } => true,
        IrOpaqueExpression { Operation: IInlineArrayAccessOperation } => true,
        _ => false
    };

    // The element is checked before the split, after its parts, unless an operation after the split checks it
    private static void AddCheck(IrExpression element, bool beforeSplit, ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (beforeSplit)
        {
            steps.Add(new IrSpillCheck(element));
        }
    }

    // Whether a branch of a ref conditional names the same variable after the split. Its parts cannot be evaluated before
    // the split, since C# evaluates them only on that branch; the rule is that of CURI0062
    private static bool StaysSelected(IrSpillPlanner planner, IrExpression branch, in IrSpillContext context)
    {
        if (SelectsTheSamePlace(planner, branch, context))
        {
            return true;
        }

        var model = planner.Compilation.GetCachedSemanticModel(planner.Tree);
        return planner.Tree.GetRoot().FindNode(branch.Source.Span, getInnermostNodeForTie: true) is
                   ExpressionSyntax syntax &&
               StableSelection.TryGetEffects(model.GetSafeOperation(syntax), model, isBranch: true, out var effects) &&
               !effects.DataInterferesWith(context.Later);
    }

    // Whether location names the same variable after the split as before it: a variable, an element of an array that
    // stays in place at an index that does, a field of such a variable, or a ref conditional of them whose condition
    // stays. A ref local or ref parameter is left out: the frame does not hold one
    private static bool SelectsTheSamePlace(IrSpillPlanner planner, IrExpression location, in IrSpillContext context) =>
        location switch
        {
            IrVariableReference { Variable.RefKind: RefKind.None } => true,
            IrElementReference element =>
                IrStayInPlace.Stays(element.Receiver, context.Others, context.Later, planner.Compilation) &&
                IrStayInPlace.StaysAsIndex(element.Index, context.Others, context.Later, planner.Compilation),
            IrFieldReference { Receiver: { Type.IsValueType: true } receiver } =>
                SelectsTheSamePlace(planner, receiver, context),
            IrConditional { IsRef: true } conditional =>
                IrStayInPlace.StaysAsIndex(conditional.Condition, context.Others, context.Later,
                    planner.Compilation) &&
                SelectsTheSamePlace(planner, conditional.WhenTrue, context) &&
                SelectsTheSamePlace(planner, conditional.WhenFalse, context),
            _ => false
        };

    // [WHY] A field of a struct value is not a variable in C#: the IR never makes it a location (the builder's
    // invariants), and spilling its receiver would write a copy, so such a node is not planned
    private static bool IsStructValue(IrExpression receiver) =>
        receiver is { Type.IsValueType: true, Category: IrCategory.Value };

    // [WHY] The index of a target that is not an argument of a call that splits is read once, before the split, and
    // never again: one that cannot throw and reads only what stays in place (IrStayInPlace.StaysAsIndex) gives the
    // same value after the split. The arguments of a call that splits keep the narrower rule of the syntax passes
    // until the plan replaces them.
    private static void PlanIndex(IrSpillPlanner planner, IrExpression index, in IrSpillContext context,
        ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (context.Role == IrSpillRole.TargetPart && !planner.Holds(index) &&
            IrStayInPlace.StaysAsIndex(index, context.Others, context.Later, planner.Compilation))
        {
            return;
        }

        planner.PlanValueBefore(index, context, steps);
    }
}
