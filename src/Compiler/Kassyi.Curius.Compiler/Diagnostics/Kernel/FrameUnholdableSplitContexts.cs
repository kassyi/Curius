using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// Finds the forms where a call that splits the CPU state machine stands after a value or a reference that C#
/// evaluates first and that the frame of the state machine cannot carry across the split (CURI0062).
/// </summary>
/// <remarks>
/// [WHY] The frame holds values only (a ref local or a ref struct variable across a split is CURI0039). The lowering
/// hoists a split out of its statement and runs everything that C# evaluates before it afterwards, unless it spills
/// that into a frame temporary. A variable that a call, a property or an indexer selects by reference, and a ref
/// struct value, cannot be spilled, so the statement is split in the syntax passes, which evaluate the split first: the
/// target is selected and the value is made after the split, in another order than C# defines, and no diagnostic says
/// so. Roslyn rejects the same forms across <c>await</c> and <c>yield</c> (CS8178, CS4007). Where the stack models
/// keep such a reference or a span in a local of the thread's stack, the form is accepted (#2105).
/// </remarks>
internal static class FrameUnholdableSplitContexts
{
    /// <summary>The CURI0062 context of a split in the value assigned to a variable that a call or a property selects.</summary>
    public static string RefReturnTargetContext => StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue);

    /// <summary>The CURI0062 context of a split after a ref struct value that the same expression evaluates first.</summary>
    public static string RefStructValueContext => StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallAfterRefStructValue);

    /// <summary>What CURI0062 reports: the node it points at, the callee and the placement and context texts.</summary>
    internal readonly record struct Report(SyntaxNode Node, string CalleeName, string Placement, string Context);

    private readonly record struct SplitCall(IInvocationOperation Call, string Placement);

    // What runs after one target of an assignment (the later targets of a deconstruction and the value), and whether the
    // parts that select the target are bound in front of the statement (SplitAssignmentBinder) or stay with it
    private readonly record struct TargetPlace(
        IAssignmentOperation Assignment,
        ImmutableArray<ExpressionSyntax> Following,
        SemanticModel Model,
        bool BindsParts = true);

    /// <summary>
    /// The report for an assignment with a target that is a variable that a call, a property or an indexer selects by
    /// reference (or a field of one) and with a split that C# runs after that selection, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// [WHY] C# selects the target before it evaluates the value (§12.21.2), and the targets of a deconstruction from
    /// left to right: <c>GetSlot(i) = Left() &amp;&amp; Right()</c> and <c>(GetSlot(i), a[Right()]) = v</c> call
    /// <c>GetSlot</c> first. The frame cannot keep the reference across the split, so the CPU state machine would call
    /// it after <c>Right</c>.
    /// </remarks>
    public static Report? FindRefReturnTargetSplit(AssignmentExpressionSyntax assignment, SemanticModel model,
        bool buildsCpuPaths)
    {
        if (!HasInvocation(assignment) ||
            model.GetSafeOperation(assignment) is not IAssignmentOperation operation)
        {
            return null;
        }

        return FindTargetSplit(operation, model, buildsCpuPaths) is { } split
            ? new Report(assignment.Left, split.Call.TargetMethod.Name, split.Placement, RefReturnTargetContext)
            : null;
    }

    /// <summary>
    /// The index in <see cref="DeconstructionTargets.Leaves(AssignmentExpressionSyntax)"/> of the first target of
    /// <paramref name="assignment"/> that the state machine leaves where it stands together with every target after it,
    /// or the number of targets when there is none; <see langword="null"/> when the assignment maps to no assignment of
    /// the source.
    /// </summary>
    /// <remarks>
    /// [WHY] The lowering (<see cref="SplitAssignmentBinder"/>) binds what selects a target in front of the statement,
    /// where the splits go too, unless a target before it is held: that would run before a selection that C# makes
    /// first. <see cref="FindRefReturnTargetSplit"/> checks the targets from this one on against everything that moves
    /// in front of the statement, so both ask this one rule for where the binding ends.
    /// </remarks>
    /// <param name="assignment">An assignment of the source, or one of a lowered tree that maps to it.</param>
    /// <param name="model">A semantic model of the compilation.</param>
    public static int? FindFirstHeldTarget(AssignmentExpressionSyntax assignment, SemanticModel model)
    {
        if (!model.TryGetOriginalNode(assignment, out var original, out var originalModel) ||
            original is not AssignmentExpressionSyntax source ||
            originalModel.GetOperation(source) is not IAssignmentOperation operation)
        {
            return null;
        }

        var leaves = ImmutableArray.CreateBuilder<IOperation>();
        CollectTargets(operation.Target, leaves);
        if (leaves.Count != DeconstructionTargets.Leaves(assignment).Length)
        {
            return null;
        }

        for (var i = 0; i < leaves.Count; i++)
        {
            if (IsHeld(leaves[i],
                    new TargetPlace(operation, GetFollowing(operation, leaves, i, originalModel), originalModel)))
            {
                return i;
            }
        }

        return leaves.Count;
    }

    // Whether the state machine can neither bind the target before what follows it nor evaluate it after that with the
    // same result
    private static bool IsHeld(IOperation leaf, in TargetPlace place) =>
        SelectsVariableByReference(leaf, place) || IsUnknownTarget(leaf, place.Model);

    // The first split that runs after a target is selected by reference: in what the target evaluates after the
    // selection, in a later target or in the value. A split in a later target or in the value is let through where the
    // state machine keeps the C# result (KeepsOrderAfterHeldTargets, KeepsOrderBeforeValue)
    private static SplitCall? FindTargetSplit(IAssignmentOperation assignment, SemanticModel model,
        bool buildsCpuPaths)
    {
        var leaves = ImmutableArray.CreateBuilder<IOperation>();
        CollectTargets(assignment.Target, leaves);
        var value = GetFollowing(assignment, leaves, leaves.Count - 1, model);
        var isSelected = false;
        // Whether the value alone, without the targets after it, leaves every held target what it is
        var staysBeforeValue = true;
        // What the targets from the first selected one on read and write where they stand, or null once one of them is
        // not held in place by a form that the check below knows
        ExpressionEffects? held = default(ExpressionEffects);
        for (var i = 0; i < leaves.Count; i++)
        {
            if (isSelected && FindFirstSplit(leaves[i], model, buildsCpuPaths) is { } later &&
                !(held is { } inPlace && KeepsOrderAfterHeldTargets(leaves[i], inPlace, model, buildsCpuPaths)))
            {
                return later;
            }

            var place = new TargetPlace(assignment, GetFollowing(assignment, leaves, i, model), model);
            var selects = IsHeld(leaves[i], place);
            if (selects && FindSplitAfterSelection(leaves[i], place, buildsCpuPaths) is { } own)
            {
                return own;
            }

            if (selects || isSelected)
            {
                held = held is { } earlier && InPlaceEffects(leaves[i], selects, model) is { } effects
                    ? earlier.Union(effects)
                    : null;
            }

            isSelected |= selects;
            staysBeforeValue &= !selects ||
                                !IsHeld(leaves[i], place with { Following = value, BindsParts = false });
        }

        if (!isSelected || FindFirstSplit(assignment.Value, model, buildsCpuPaths) is not { } split)
        {
            return null;
        }

        return staysBeforeValue && held is { } targets && KeepsOrderBeforeValue(targets, value, model, buildsCpuPaths)
            ? null
            : split;
    }

    // What a target that stands in place after a held one reads and writes: the selection of a held target, the parts
    // of the location of any other. Null for a selected target that is not held (a setter, an unknown form)
    private static ExpressionEffects? InPlaceEffects(IOperation leaf, bool selects, SemanticModel model)
    {
        if (leaf.Syntax is not ExpressionSyntax target)
        {
            return null;
        }

        if (!selects)
        {
            return PlaceEffects(target, model);
        }

        return DeconstructionTargets.Classify(target, model) switch
        {
            DeconstructionTargetKind.Reference => SelectionEffects(leaf, model),
            // The setter runs when the value is stored, so only what selects its receiver is ordered
            DeconstructionTargetKind.SetterOfReference
                when leaf is IPropertyReferenceOperation { Arguments.IsEmpty: true, Instance: { } instance } &&
                     IsRefConditional(instance) => SelectionEffects(instance, model),
            _ => null
        };
    }

    // A ref conditional, or a field or an inline array element of the variable it selects
    private static bool IsRefConditional(IOperation target) => target switch
    {
        IParenthesizedOperation parenthesized => IsRefConditional(parenthesized.Operand),
        IFieldReferenceOperation { Instance: { } instance } => IsRefConditional(instance),
        IInlineArrayAccessOperation element => IsRefConditional(element.Instance),
        IConditionalOperation { IsRef: true } => true,
        _ => false
    };

    // The targets of a deconstruction in the order C# evaluates them, or the one target of another assignment
    private static void CollectTargets(IOperation target, ImmutableArray<IOperation>.Builder leaves)
    {
        switch (target)
        {
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements)
                {
                    CollectTargets(element, leaves);
                }

                break;
            case IParenthesizedOperation { Operand: ITupleOperation nested }:
                CollectTargets(nested, leaves);
                break;
            default:
                leaves.Add(target);
                break;
        }
    }

    private static ImmutableArray<ExpressionSyntax> GetFollowing(IAssignmentOperation assignment,
        ImmutableArray<IOperation>.Builder leaves, int index, SemanticModel model)
    {
        var following = ImmutableArray.CreateBuilder<ExpressionSyntax>(leaves.Count - index);
        for (var i = index + 1; i < leaves.Count; i++)
        {
            if (leaves[i].Syntax is ExpressionSyntax later)
            {
                following.Add(later);
            }
        }

        if (assignment.Value.Syntax is ExpressionSyntax value)
        {
            AddValue(following, value, model);
        }

        return following.ToImmutable();
    }

    // [WHY] A tuple literal evaluates its elements from left to right and raises nothing itself (ExpressionTraps has no
    // ITupleOperation, so the whole literal would count as an operation that may throw): its elements are the operands.
    // A literal that a user-defined conversion turns into another type stays whole
    private static void AddValue(ImmutableArray<ExpressionSyntax>.Builder following, ExpressionSyntax value,
        SemanticModel model)
    {
        if (value.UnwrapParenthesesAndNullForgiving() is TupleExpressionSyntax tuple &&
            model.GetOperation(tuple) is ITupleOperation &&
            !model.GetConversion(tuple).IsUserDefined)
        {
            foreach (var argument in tuple.Arguments)
            {
                AddValue(following, argument.Expression, model);
            }

            return;
        }

        following.Add(value);
    }

    // A target of a deconstruction or of ??= that the lowering has no form for (DeconstructionTargets)
    private static bool IsUnknownTarget(IOperation leaf, SemanticModel model) =>
        leaf.Parent is ITupleOperation or ICoalesceAssignmentOperation && leaf.Syntax is ExpressionSyntax target &&
        DeconstructionTargets.Classify(target, model) == DeconstructionTargetKind.Unknown;

    // What selecting a target that DeconstructionTargets binds as a reference reads and writes: a call without a
    // receiver, a ref conditional or an element of a span that a variable holds, or a field or an inline array element
    // of one; null for any other selection
    private static ExpressionEffects? SelectionEffects(IOperation target, SemanticModel model) =>
        target switch
        {
            IParenthesizedOperation parenthesized => SelectionEffects(parenthesized.Operand, model),
            IFieldReferenceOperation { Field.IsStatic: false, Instance: { } instance } =>
                SelectionEffects(instance, model),
            IInlineArrayAccessOperation { Argument.Syntax: ExpressionSyntax index } element =>
                SelectionEffects(element.Instance, model)?.Union(ExpressionEffects.Of(index, model)),
            IPropertyReferenceOperation
            {
                Property.RefKind: not RefKind.None, Instance: { Type.IsRefLikeType: true } span,
                Syntax: ElementAccessExpressionSyntax element
            } when span.IsVariable() => PlaceEffects(element, model),
            IInvocationOperation
            {
                Instance: null, TargetMethod.RefKind: not RefKind.None, Syntax: ExpressionSyntax call
            } invocation => CallSelectionEffects(invocation, call, model),
            IConditionalOperation { IsRef: true, Syntax: ConditionalExpressionSyntax conditional } =>
                ExpressionEffects.Of(conditional.Condition, model)
                    .Union(PlaceEffects(conditional.WhenTrue, model))
                    .Union(PlaceEffects(conditional.WhenFalse, model)),
            _ => null
        };

    // [WHY] The place that a call returns is compared by its arguments, by value or by reference: every split writes
    // memory (ExpressionEffects counts a warp collective and a barrier as a write) and every callee reads it, so
    // counting the reads of the callee would refuse every call target. What the call itself writes is kept
    private static ExpressionEffects CallSelectionEffects(IInvocationOperation invocation, ExpressionSyntax call,
        SemanticModel model)
    {
        var reads = default(VariableSet);
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Value.Syntax is not ExpressionSyntax value)
            {
                continue;
            }

            var effects = argument.Parameter is { RefKind: not RefKind.None }
                ? ExpressionEffects.OfLocation(value, model)
                : ExpressionEffects.Of(value, model);
            reads = reads.Union(effects.Reads);
        }

        return new ExpressionEffects(reads, ExpressionEffects.Of(call, model).Writes);
    }

    // [WHY] The state machine leaves a held target in place and hoists each split of a later target in front of the
    // statement, with the operands that C# evaluates before the split and that cannot be read after it
    // (SpilledArguments): those run before the selection. The order is kept when they write nothing the selection reads
    // and read and write nothing it writes. The array and the earlier indices of an element stay in the statement, so
    // they are read after the split: nothing after them may change them. A split under any operation outside the list
    // below is reported
    private static bool KeepsOrderAfterHeldTargets(IOperation leaf, in ExpressionEffects selections,
        SemanticModel model, bool buildsCpuPaths)
    {
        var moved = default(ExpressionEffects);
        foreach (var operation in leaf.DescendantsAndSelf())
        {
            if (operation is IInvocationOperation call && ClassifySplit(call, model, buildsCpuPaths) != null &&
                !TryAddMoved(call.Syntax, leaf.Syntax, model, ref moved))
            {
                return false;
            }
        }

        return !selections.DataInterferesWith(moved);
    }

    // [WHY] A held target, and every target after it, stands where it stood, so it runs after what the lowering hoists
    // out of the value: each split with the operands before it, and the elements of a tuple literal before the last split
    // (SplitAssignmentBinder.BindElements). The order is kept when the targets and what moves leave each other alone.
    // What the value evaluates after its last split stays in the statement, after the targets
    private static bool KeepsOrderBeforeValue(in ExpressionEffects targets, ImmutableArray<ExpressionSyntax> elements,
        SemanticModel model, bool buildsCpuPaths)
    {
        var lastSplit = elements.Length - 1;
        while (lastSplit >= 0 && FindFirstSplit(elements[lastSplit], model, buildsCpuPaths) == null)
        {
            lastSplit--;
        }

        var moved = default(ExpressionEffects);
        for (var i = 0; i <= lastSplit; i++)
        {
            if (!TryAddMovedOfElement(elements, i, model, buildsCpuPaths, ref moved))
            {
                moved = moved.Union(ExpressionEffects.Of(elements[i], model));
            }
        }

        var writes = moved.Writes;
        // The other threads run before a split ends
        writes.Memory = true;
        return !targets.DataInterferesWith(new ExpressionEffects(moved.Reads, writes));
    }

    // Adds what moves of the element: its splits with their left operands, or nothing for a value that is read in place.
    // False when all of it may move
    private static bool TryAddMovedOfElement(ImmutableArray<ExpressionSyntax> elements, int index, SemanticModel model,
        bool buildsCpuPaths, ref ExpressionEffects moved)
    {
        var element = elements[index];
        if (FindFirstSplit(element, model, buildsCpuPaths) == null)
        {
            for (var i = index + 1; i < elements.Length; i++)
            {
                if (!IsReadInPlace(element, elements[i], model))
                {
                    return false;
                }
            }

            return true;
        }

        var partial = moved;
        foreach (var node in element.DescendantNodesAndSelf())
        {
            if (node is InvocationExpressionSyntax &&
                model.GetOperation(node) is IInvocationOperation call &&
                ClassifySplit(call, model, buildsCpuPaths) != null &&
                !TryAddMoved(node, element, model, ref partial))
            {
                return false;
            }
        }

        moved = partial;
        return true;
    }

    private static SplitCall? FindFirstSplit(ExpressionSyntax expression, SemanticModel model, bool buildsCpuPaths) =>
        model.GetOperation(expression.UnwrapParenthesesAndNullForgiving()) is { } operation
            ? FindFirstSplit(operation, model, buildsCpuPaths)
            : null;

    // Adds the split and the left operands of the binary operators on its way up to the target, which C# evaluates before
    // it. False for a place outside the list, and for an array or an earlier index of an element that the split, or what
    // stands with it in its index, changes
    private static bool TryAddMoved(SyntaxNode split, SyntaxNode target, SemanticModel model,
        ref ExpressionEffects moved)
    {
        if (split is not ExpressionSyntax call)
        {
            return false;
        }

        moved = moved.Union(ExpressionEffects.Of(call, model));
        for (var child = split; child != target;)
        {
            if (child.Parent is not { } parent)
            {
                return false;
            }

            switch (parent)
            {
                case ParenthesizedExpressionSyntax:
                case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression }:
                case ArgumentSyntax { Parent: BracketedArgumentListSyntax }:
                    break;
                case BinaryExpressionSyntax binary when
                    !binary.IsKind(SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression,
                        SyntaxKind.CoalesceExpression) &&
                    model.GetOperation(binary) is IBinaryOperation { OperatorMethod: null }:
                    if (child == binary.Right)
                    {
                        AddLeftOperand(binary, model, ref moved);
                    }

                    break;
                case BracketedArgumentListSyntax { Parent: ElementAccessExpressionSyntax element } indices when
                    child is ArgumentSyntax splitIndex && IsPlainElement(element, model):
                    if (!IsUnchangedBy(element.Expression, splitIndex.Expression, model))
                    {
                        return false;
                    }

                    foreach (var index in indices.Arguments)
                    {
                        if (index == child)
                        {
                            break;
                        }

                        if (!IsUnchangedBy(index.Expression, splitIndex.Expression, model))
                        {
                            return false;
                        }
                    }

                    break;
                case ElementAccessExpressionSyntax element when IsPlainElement(element, model):
                    break;
                default:
                    return false;
            }

            child = parent;
        }

        return true;
    }

    // An element of an array, or of a span that a variable holds: naming it runs no code of the user
    private static bool IsPlainElement(ElementAccessExpressionSyntax element, SemanticModel model) =>
        model.GetOperation(element) switch
        {
            IArrayElementReferenceOperation => true,
            IPropertyReferenceOperation { Property.RefKind: not RefKind.None } indexer => IsPlainProperty(indexer),
            _ => false
        };

    // A left operand that the lowering reads after the split stays out (SpilledArguments.IsSpilledLeftOperand), which C#
    // reads after the selection too
    private static void AddLeftOperand(BinaryExpressionSyntax binary, SemanticModel model, ref ExpressionEffects moved)
    {
        if (!IsReadInPlace(binary.Left, binary.Right, model))
        {
            moved = moved.Union(ExpressionEffects.Of(binary.Left, model));
        }
    }

    // Whether the lowering reads operand where it stands, after a split in later: a literal, a constant, or a local or
    // parameter that no other name reaches and that later does not write
    private static bool IsReadInPlace(ExpressionSyntax operand, ExpressionSyntax later, SemanticModel model) =>
        operand is LiteralExpressionSyntax ||
        model.GetSafeConstantValue(operand).HasValue ||
        (operand is IdentifierNameSyntax && IsUnchangedBy(operand, later, model));

    // Whether operand gives after later what it gives before it: it changes nothing, raises nothing and reads only
    // locals that no other name reaches and that later does not write
    private static bool IsUnchangedBy(ExpressionSyntax operand, ExpressionSyntax later, SemanticModel model)
    {
        var effects = ExpressionEffects.Of(operand, model);
        return effects.Writes.IsEmpty &&
               !effects.MayThrow &&
               !effects.Reads.Memory &&
               !effects.Reads.AllLocals &&
               !effects.Reads.Overlaps(ExpressionEffects.Of(later, model).Writes);
    }

    // [WHY] The index of an element of the selected variable, and the arguments of an indexer of it, run after the
    // variable is selected: GetSlot(i)[Shuffle(x)] calls GetSlot first
    private static SplitCall? FindSplitAfterSelection(IOperation target, in TargetPlace place, bool buildsCpuPaths)
    {
        switch (target)
        {
            case IParenthesizedOperation parenthesized:
                return FindSplitAfterSelection(parenthesized.Operand, place, buildsCpuPaths);
            case IFieldReferenceOperation { Instance: { } instance }:
                return FindSplitAfterSelection(instance, place, buildsCpuPaths);
            case IInlineArrayAccessOperation element when SelectsVariableByReference(element.Instance, place):
                return FindSplitAfterSelection(element.Instance, place, buildsCpuPaths) ??
                       FindFirstSplit(element.Argument, place.Model, buildsCpuPaths);
            case IPropertyReferenceOperation { Instance: { } instance } property
                when SelectsVariableByReference(instance, place):
                return FindSplitAfterSelection(instance, place, buildsCpuPaths) ??
                       FindFirstSplitOfArguments(property, place.Model, buildsCpuPaths);
            // An index that writes the span it follows
            case IPropertyReferenceOperation { Instance: { Type.IsRefLikeType: true } span } element
                when SelectsVariableByReference(element,
                    place with { Following = ImmutableArray<ExpressionSyntax>.Empty }) && span.IsVariable():
                return FindFirstSplitOfArguments(element, place.Model, buildsCpuPaths);
            default:
                return null;
        }
    }

    private static SplitCall? FindFirstSplitOfArguments(IPropertyReferenceOperation indexer, SemanticModel model,
        bool buildsCpuPaths)
    {
        foreach (var argument in indexer.Arguments)
        {
            if (FindFirstSplit(argument, model, buildsCpuPaths) is { } split)
            {
                return split;
            }
        }

        return null;
    }

    /// <summary>
    /// The report for <paramref name="invocation"/> when it is a split that another operand of its expression
    /// follows, one that evaluates a ref struct value (a span that a call returns, the receiver of a method of it)
    /// before it, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// [WHY] <c>data.AsSpan(a).Slice(Shuffle(x), 1)</c> makes the span first. The frame cannot hold a ref struct, so
    /// the split would run before the span is made, and its operands would be evaluated after the split. A ref
    /// struct variable that the user declares is CURI0039's. Only the first split after the value reports, so that a
    /// value followed by two splits is reported once.
    /// </remarks>
    public static Report? FindHeldRefStructValue(InvocationExpressionSyntax invocation, SemanticModel model,
        bool buildsCpuPaths)
    {
        // Most calls split nothing: the symbol decides before an operation tree is made for the call
        if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol callee ||
            !Splits(callee, model.Compilation, buildsCpuPaths) ||
            model.GetSafeOperation(invocation) is not IInvocationOperation call ||
            ClassifySplit(call, model, buildsCpuPaths) is not { } split)
        {
            return null;
        }

        var child = (IOperation)call;
        for (var parent = call.Parent; parent != null && !EndsEvaluation(parent); child = parent, parent = parent.Parent)
        {
            // Only the condition runs before both branches of ?:, and it is a bool
            if (parent is IConditionalOperation)
            {
                continue;
            }

            var held = FindHeldValue(parent, child);
            if (held != null && IsFirstSplitAfter(parent, held, child, model, buildsCpuPaths, call))
            {
                if (IsReportedAtAssignmentTarget(parent, call, model, buildsCpuPaths))
                {
                    return null;
                }

                // The value of a named or modified argument, not the argument with its name or modifier
                var node = held is IArgumentOperation argument ? argument.Value.Syntax : held.Syntax;
                return new Report(node, call.TargetMethod.Name, split.Placement, RefStructValueContext);
            }
        }

        return null;
    }

    // [WHY] One split gets one report: where it is the first split after a target of an enclosing assignment is
    // selected by reference, FindRefReturnTargetSplit reports it at the target, which C# selects before the span
    private static bool IsReportedAtAssignmentTarget(IOperation? parent, IInvocationOperation call,
        SemanticModel model, bool buildsCpuPaths)
    {
        for (; parent != null && !EndsEvaluation(parent); parent = parent.Parent)
        {
            if (parent is IAssignmentOperation assignment &&
                FindTargetSplit(assignment, model, buildsCpuPaths)?.Call == call)
            {
                return true;
            }
        }

        return false;
    }

    // The first child of parent before child that evaluates a ref struct value that is not a variable
    private static IOperation? FindHeldValue(IOperation parent, IOperation child)
    {
        foreach (var earlier in parent.ChildOperations)
        {
            if (earlier == child)
            {
                return null;
            }

            // The target of an assignment is a variable or a setter call, not a value that an operand holds
            if (parent is IAssignmentOperation assignment && earlier == assignment.Target)
            {
                continue;
            }

            if (IsRefStructValue(earlier))
            {
                return earlier;
            }
        }

        return null;
    }

    // A call result, a creation or a conversion of such a value. A variable (a local span, a ref returned span) is kept
    // in a local, which CURI0039 and the cross-barrier rules report
    private static bool IsRefStructValue(IOperation operation)
    {
        var value = operation is IArgumentOperation argument ? argument.Value : operation;
        if (value.Type is not { IsRefLikeType: true })
        {
            return false;
        }

        while (value is IConversionOperation { IsImplicit: true } or IParenthesizedOperation)
        {
            value = value is IConversionOperation conversion
                ? conversion.Operand
                : ((IParenthesizedOperation)value).Operand;
        }

        return !value.IsVariable();
    }

    private static bool IsFirstSplitAfter(IOperation parent, IOperation held, IOperation lastChild,
        SemanticModel model, bool buildsCpuPaths, IInvocationOperation call)
    {
        var seen = false;
        foreach (var sibling in parent.ChildOperations)
        {
            seen |= sibling == held;
            if (seen && sibling != held && FindFirstSplit(sibling, model, buildsCpuPaths) is { } first)
            {
                return first.Call == call;
            }

            if (sibling == lastChild)
            {
                break;
            }
        }

        return true;
    }

    // A statement ends what one expression evaluates (a call in a lambda body is reported at the call itself, so it
    // never reaches this check)
    private static bool EndsEvaluation(IOperation operation) =>
        operation.Syntax is StatementSyntax or MemberDeclarationSyntax;

    // A call, a property or an indexer that returns by reference, a ref conditional, and a field, an inline array
    // element or a setter of such a variable. An element of a span that is a variable is the span's own, kept in a
    // local: its index is bound, and it is held only where the span itself may change (IsReselectedSpanElement). The
    // place holds what the target waits for: a ref conditional that the split cannot reorder is left alone
    private static bool SelectsVariableByReference(IOperation? target, in TargetPlace place) =>
        target switch
        {
            IParenthesizedOperation parenthesized => SelectsVariableByReference(parenthesized.Operand, place),
            IInvocationOperation call => call.TargetMethod.RefKind != RefKind.None,
            IPropertyReferenceOperation { Property.RefKind: not RefKind.None } property =>
                property.Instance is not { Type.IsRefLikeType: true } span || !span.IsVariable() ||
                IsReselectedSpanElement(property, span, place),
            // A setter that a variable selected by reference receives: C# selects the variable before the value. A ref
            // struct value is made before the value as well and the frame cannot keep it
            IPropertyReferenceOperation { Instance: { } instance } =>
                IsRefStructValue(instance) || SelectsVariableByReference(instance, place),
            IFieldReferenceOperation { Field.IsStatic: false, Instance: { } instance } =>
                SelectsVariableByReference(instance, place),
            IInlineArrayAccessOperation inlineArray => SelectsVariableByReference(inlineArray.Instance, place),
            IConditionalOperation { IsRef: true } conditional => !StaysInPlace(conditional, place),
            _ => false
        };

    // [WHY] SplitAssignmentBinder binds the index of a span element, but no temporary keeps the span across a split: the
    // element is selected again after it. So the span has to be a variable that nothing after it writes, its bound index
    // included. An assignment that the binder leaves to the split pass of the IR is not judged here
    private static bool IsReselectedSpanElement(IPropertyReferenceOperation element, IOperation span,
        in TargetPlace place)
    {
        var (operation, following, model, bindsParts) = place;
        if (operation.Syntax is not AssignmentExpressionSyntax assignment ||
            !DeconstructionTargets.BindsBeforeValue(assignment, model))
        {
            return false;
        }

        if (span.Syntax is not ExpressionSyntax receiver || SelectsVariableByReference(span, place))
        {
            return true;
        }

        return (bindsParts && WritesSpan(GetIndices(element), receiver, span.Type, model)) ||
               WritesSpan(following, receiver, span.Type, model);
    }

    private static bool WritesSpan(ImmutableArray<ExpressionSyntax> expressions, ExpressionSyntax receiver,
        ITypeSymbol? type, SemanticModel model) =>
        expressions
            .AsStackEnumerable()
            .Any((Variable: ExpressionEffects.RootOf(receiver, model), Type: type, Model: model),
                static (expression, s) => s.Variable.Memory
                    ? MayWriteRefStruct(expression, s.Type, s.Model)
                    : ExpressionEffects.Of(expression, s.Model).Writes.Overlaps(s.Variable)
            );

    // Whether the expression may write a variable of the span type that has another name (a ref parameter). [WHY] No
    // array, static field, class or shared memory holds a ref struct, so a write to an element or a field writes no span:
    // only an assignment of the type, a ref or out argument that names it, or a pointer to it does, or the same with a
    // ref struct of the user, which may hold the span, and a member of one that may write its own fields. The ref span of
    // a kernel is one variable of all its threads, but every thread runs the value up to the same split, so what another
    // thread writes there stands in the expression too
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
                    : argument.Parameter is not { RefKind: RefKind.None or RefKind.In or RefKind.RefReadOnlyParameter } &&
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

    private static ImmutableArray<ExpressionSyntax> GetIndices(IPropertyReferenceOperation element)
    {
        var indices = ImmutableArray.CreateBuilder<ExpressionSyntax>(element.Arguments.Length);
        foreach (var argument in element.Arguments)
        {
            if (argument.Value.Syntax is ExpressionSyntax index)
            {
                indices.Add(index);
            }
        }

        return indices.ToImmutable();
    }

    // The whole target is evaluated after the split, so it stays in place only when that gives what C# gets before the
    // value: it is made of the operations of IsPlainSelection alone, and reads no memory (another thread may write it
    // across the split) and no variable that the value writes. A variable or an element that a branch names is the same
    // place before and after the split, whatever its value. What else the order decides is left to ValueWritesMemory
    private static bool StaysInPlace(IConditionalOperation conditional, in TargetPlace place)
    {
        var (operation, following, model, _) = place;
        // [WHY] Parentheses and x! have no operation, so the syntax of the value may stand deeper than the
        // assignment: the assignment is taken from its own operation, not from the parent of the value.
        // The value of ??= runs only when the target is null, so the target must be read before it
        if (conditional.Syntax is not ConditionalExpressionSyntax syntax ||
            operation.Syntax is not AssignmentExpressionSyntax assignment ||
            operation.Value.Syntax is not ExpressionSyntax ||
            assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression) ||
            !IsPlainSelection(conditional))
        {
            return false;
        }

        var isCompound = !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression);
        var selection = ExpressionEffects.Of(syntax.Condition, model)
            .Union(PlaceEffects(syntax.WhenTrue, model))
            .Union(PlaceEffects(syntax.WhenFalse, model));
        if (!TryAddMemberPath(conditional, isCompound, model, ref selection))
        {
            return false;
        }

        var effects = default(ExpressionEffects);
        foreach (var later in following)
        {
            effects = effects.Union(ExpressionEffects.Of(later, model));
        }

        var writes = effects.Writes;
        // [WHY] Set for every split, whatever the value itself writes: the other threads run before it ends
        writes.Memory = true;
        if (selection.DataInterferesWith(new ExpressionEffects(effects.Reads, writes)))
        {
            return false;
        }

        // A check that C# makes before the value (a divisor of the condition, the bounds of an element that a branch
        // names) would come after what the value writes, and a compound assignment would read its target after it
        if ((selection.MayThrow || isCompound) &&
            following.AsStackEnumerable().Any(model, static (later, m) => ValueWritesMemory(later, m)))
        {
            return false;
        }

        // C# throws the error of the target and never evaluates the value; after the split the error of the value would
        // come first. [WHY] Two element errors are let through: both are the same error of an index, and refusing them
        // would refuse (c ? ref a[i] : ref b[i]) += Warp.ShuffleSync(mask, a[i], 0). Only the place that is named
        // differs, or the exception when one array is null and the index of the other is out of range
        return !(selection.MayThrow && effects.MayThrow) ||
               (SelectedTarget(conditional).Syntax is ExpressionSyntax target &&
                ExpressionTraps.MayTrapOnElementsOnly(target, model) &&
                following.AsStackEnumerable()
                    .All(model, static (later, m) => !ExpressionEffects.Of(later, m).MayThrow ||
                                                   ExpressionTraps.MayTrapOnElementsOnly(later, m)));
    }

    // The target that the conditional selects: the target of the assignment, or the element of a deconstruction that
    // holds it. [WHY] The other targets of a deconstruction are evaluated before it or are among the following operands
    private static IOperation SelectedTarget(IConditionalOperation conditional)
    {
        IOperation target = conditional;
        while (target.Parent is { } parent && parent is not (IAssignmentOperation or ITupleOperation))
        {
            target = parent;
        }

        return target;
    }

    // Adds the members and elements that the target names of the selected variable, (c ? ref u : ref v)[k].F: their
    // indices are evaluated before the value too. Any other operation around the conditional is refused
    private static bool TryAddMemberPath(IConditionalOperation conditional, bool isCompound, SemanticModel model,
        ref ExpressionEffects selection)
    {
        for (var parent = conditional.Parent; parent is not (IAssignmentOperation or ITupleOperation); parent = parent.Parent)
        {
            switch (parent)
            {
                case IParenthesizedOperation or IFieldReferenceOperation:
                    break;
                case IInlineArrayAccessOperation { Argument: { Syntax: ExpressionSyntax index } argument }
                    when IsPlainSelection(argument):
                    // A variable index is checked against the length when the element is named
                    selection = selection.Union(ExpressionEffects.Of(index, model))
                        .WithThrow(!argument.ConstantValue.HasValue);
                    break;
                // A compound assignment calls the getter before the value
                case IPropertyReferenceOperation { Arguments.IsEmpty: true } property
                    when !isCompound || ExpressionTraps.IsTrapFreeProperty(property.Property):
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    // [WHY] A closed list: an operation that runs code of the user (a call, a getter, an operator or a conversion), or that
    // is not known here, is refused, since its effects cannot be ordered against the split
    private static bool IsPlainSelection(IOperation operation)
    {
        if (operation.ConstantValue.HasValue)
        {
            return true;
        }

        // A null test (is null, is not null) reads its operand and runs no code of the user; the other patterns that
        // device code holds declare a variable or test a type, and are refused
        if (operation is IIsPatternOperation isPattern)
        {
            return IsNullPattern(isPattern.Pattern) && IsPlainSelection(isPattern.Value);
        }

        var isPlain = operation switch
        {
            IConditionalOperation or IParenthesizedOperation or IArgumentOperation or ILocalReferenceOperation or
                IParameterReferenceOperation or IInstanceReferenceOperation or IFieldReferenceOperation or
                IArrayElementReferenceOperation or IInlineArrayAccessOperation or ILiteralOperation or
                IDefaultValueOperation or ISimpleAssignmentOperation => true,
            IBinaryOperation binary => binary.OperatorMethod is null,
            IUnaryOperation unary => unary.OperatorMethod is null,
            IIncrementOrDecrementOperation step => step.OperatorMethod is null,
            IConversionOperation conversion => conversion.OperatorMethod is null,
            ICompoundAssignmentOperation compound => compound is
            {
                OperatorMethod: null, InConversion.IsUserDefined: false, OutConversion.IsUserDefined: false
            },
            IPropertyReferenceOperation property => IsPlainProperty(property),
            _ => ExpressionTraps.IsPointerAccess(operation)
        };
        if (!isPlain)
        {
            return false;
        }

        foreach (var child in operation.ChildOperations)
        {
            if (!IsPlainSelection(child))
            {
                return false;
            }
        }

        return true;
    }

    // The pattern null or not null
    private static bool IsNullPattern(IPatternOperation pattern) => pattern switch
    {
        IConstantPatternOperation constant => constant.Value.ConstantValue is { HasValue: true, Value: null },
        INegatedPatternOperation negated => negated.Pattern is IConstantPatternOperation inner &&
                                            inner.Value.ConstantValue is { HasValue: true, Value: null },
        _ => false
    };

    // A stored or intrinsic property, or an element of a span that a variable holds
    private static bool IsPlainProperty(IPropertyReferenceOperation reference) =>
        reference.Property.IsIndexer
            ? reference.Instance is { Type: INamedTypeSymbol { IsRefLikeType: true } type } instance &&
              instance.IsVariable() &&
              !EmittedUserTypes.IsEmittedUserType(type)
            : reference.Property.RefKind == RefKind.None && ExpressionTraps.IsTrapFreeProperty(reference.Property);

    // Whether evaluating the value writes memory that the program can see. [WHY] A warp collective exchanges values and
    // writes no memory of the program, but ExpressionEffects counts it as a write to keep its order among other operands.
    // It is looked through here only in the expressions listed; any other expression that holds one counts as a write
    private static bool ValueWritesMemory(ExpressionSyntax value, SemanticModel model)
    {
        if (!model.GetConversion(value).IsUserDefined)
        {
            switch (value)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    return ValueWritesMemory(parenthesized.Expression, model);
                case PostfixUnaryExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                } suppressed:
                    return ValueWritesMemory(suppressed.Operand, model);
                case CastExpressionSyntax cast when model.GetSymbolInfo(cast).Symbol is null:
                    return ValueWritesMemory(cast.Expression, model);
                case BinaryExpressionSyntax binary when
                    model.GetOperation(binary) is IBinaryOperation { OperatorMethod: null }:
                    return ValueWritesMemory(binary.Left, model) || ValueWritesMemory(binary.Right, model);
                // An element of an array is read or named without a write of its own
                case ElementAccessExpressionSyntax element when
                    model.GetOperation(element) is IArrayElementReferenceOperation:
                    return ValueWritesMemory(element.Expression, model) ||
                           element.ArgumentList.Arguments
                               .AsStackEnumerable()
                               .Any(model, static (argument, m) => ValueWritesMemory(argument.Expression, m));
                case InvocationExpressionSyntax invocation when
                    model.GetSymbolInfo(invocation).Symbol is IMethodSymbol callee &&
                    SyncIntrinsicClassifier.Classify(callee).Kind == SyncIntrinsicKind.WarpShuffle:
                    return invocation.ArgumentList.Arguments
                        .AsStackEnumerable()
                        .Any(model, static (argument, m) =>
                            !argument.RefKindKeyword.IsKind(SyntaxKind.None) ||
                            ValueWritesMemory(argument.Expression, m));
            }
        }

        return ExpressionEffects.Of(value, model).Writes.Memory;
    }

    // [WHY] The place 'a[i]' is named by the variable a and the value of i; the element itself is not read when the place
    // is chosen, so a call that writes memory does not move it (the indexer of a span reads memory in OfLocation). Its
    // null and bounds check is made when the place is chosen (ldelema), so the place keeps it
    private static ExpressionEffects PlaceEffects(ExpressionSyntax branch, SemanticModel model)
    {
        var place = (branch is RefExpressionSyntax reference ? reference.Expression : branch)
            .UnwrapParenthesesAndNullForgiving();
        if (place is not ElementAccessExpressionSyntax element)
        {
            return ExpressionEffects.OfLocation(place, model);
        }

        // An array or a span that a variable holds is read as the variable alone, not its elements. One that is read from
        // memory (the field of an element) may be another one after the split
        var receiver = ExpressionEffects.Of(element.Expression, model);
        var reads = receiver.Reads;
        reads.AllLocals = false;
        if (model.GetSymbol(element.Expression.UnwrapParenthesesAndNullForgiving()) is
            ILocalSymbol { IsRef: false } or IParameterSymbol { RefKind: RefKind.None })
        {
            reads.Memory = false;
        }

        var effects = new ExpressionEffects(reads, receiver.Writes, ExpressionTraps.MayTrap(place, model));
        foreach (var argument in element.ArgumentList.Arguments)
        {
            effects = effects.Union(ExpressionEffects.Of(argument.Expression, model));
        }

        return effects;
    }

    private static bool HasInvocation(SyntaxNode expression) =>
        expression.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(static node => node is InvocationExpressionSyntax);

    // The first call in evaluation order (operands before the call) that splits the state machine and that CURI0062 does
    // not report on its own: a call in a lambda, a local function or another context that no state is made for is
    // reported at the call itself, so ClassifySplit skips it
    private static SplitCall? FindFirstSplit(IOperation operation, SemanticModel model, bool buildsCpuPaths)
    {
        foreach (var child in operation.ChildOperations)
        {
            if (FindFirstSplit(child, model, buildsCpuPaths) is { } found)
            {
                return found;
            }
        }

        return operation is IInvocationOperation call ? ClassifySplit(call, model, buildsCpuPaths) : null;
    }

    // A warp shuffle is run in place by CUDA, so a project without CPU paths accepts it
    private static bool Splits(IMethodSymbol callee, Compilation compilation, bool buildsCpuPaths)
    {
        var intrinsic = SyncIntrinsicClassifier.Classify(callee);
        return intrinsic.SplitsStateMachine
            ? intrinsic.Kind != SyncIntrinsicKind.WarpShuffle || buildsCpuPaths
            : SuspensionAnalysis.IsSuspendingFunction(callee, compilation);
    }

    private static SplitCall? ClassifySplit(IInvocationOperation call, SemanticModel model, bool buildsCpuPaths)
    {
        var callee = call.TargetMethod;
        var intrinsic = SyncIntrinsicClassifier.Classify(callee);
        var isWarpShuffle = intrinsic.Kind == SyncIntrinsicKind.WarpShuffle;
        if (call.Syntax is not InvocationExpressionSyntax invocation || RemovedCalls.IsInRemovedCall(invocation, model))
        {
            return null;
        }

        if (!Splits(callee, model.Compilation, buildsCpuPaths))
        {
            return null;
        }

        // A device function with a by-reference argument that a call selects is reported at that argument
        if (!isWarpShuffle && BarrierUsageAnalyzer.FindNonVariableByReferenceArgument(invocation, model) != null)
        {
            return null;
        }

        // A call at a place that CURI0062 already reports at the call itself is not reported again
        var (suspendingContext, shuffleContext) = BarrierUsageAnalyzer.FindUnsupportedContexts(invocation, model);
        if ((isWarpShuffle ? shuffleContext : suspendingContext) != null)
        {
            return null;
        }

        return new SplitCall(call, isWarpShuffle
            ? SplitPointPlacement.GetWarpCallee(intrinsic.Shuffle)
            : SplitPointPlacement.SuspendingDeviceFunctionCallee);
    }
}
