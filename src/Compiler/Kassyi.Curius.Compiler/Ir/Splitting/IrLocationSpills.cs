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
/// <c>SpillSequenceSpiller</c> spills such a location by reference; the frame of the state machine holds no reference,
/// so it leaves the statement to the syntax passes (<see cref="IrSpillFallback.LocationNotRebuildable"/>).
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
            default:
                planner.Fail(IrSpillFallback.LocationNotRebuildable);
                return;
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
