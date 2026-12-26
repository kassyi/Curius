using Kassyi.Curius.Compiler.Ir.Splitting;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Evaluates into temporaries what C# evaluates before a split point (a warp shuffle, a call that suspends) of an
/// assignment or a tuple literal, before any pass moves the split in front of its statement. It handles the statements
/// that the split pass of the IR leaves to the syntax passes: a deconstruction, an assignment of a user-defined
/// <c>&amp;&amp;</c> or <c>||</c>, and a tuple literal; on the stack models also a setter target of an assignment that
/// holds a ref assignment, and an element whose index binds the ref variable of its receiver
/// (<see cref="RefBindings"/>).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ConditionalEvaluationRewriter"/> runs it on each statement before it writes a conditional operator of the
/// statement out, so the targets are bound before a split that runs on one branch only as well. What it returns goes
/// back on the work list of that pass: a part or an element that holds a split is then a statement of its own. An
/// assignment or a tuple literal that C# evaluates after another operand of its statement, which one of the two may
/// change for the other, waits for <see cref="WarpInstructionRewriter"/>, which evaluates the operands in order and
/// binds it at its turn (<see cref="Bind"/>).
/// </para>
/// <code>
/// (a[i], x) = (p, S(p = 3));     →   var i0 = i; var p0 = p; (a[i0], x) = (p0, S(p = 3));
/// (Slot(a, i), b[S(i = 3)]) = v; →   var i0 = i; (Slot(a, i0), b[S(i = 3)]) = v;
/// Slot(ref s) = l &amp;&amp; S();       →   ref var r = ref Slot(ref s); r = l &amp;&amp; S();
/// r.P = (r = ref b).X + S();     →   ref var r0 = ref r; r0.P = (r = ref b).X + S();
/// </code>
/// <para>
/// A reference is bound only where the form keeps one across a split (the stack models). On the state machine a call
/// that selects a target stays in the statement, with its arguments in temporaries. When it names the variable by them
/// alone, it gives the same one after the split. Otherwise (the function reads memory or writes) every target after it
/// stays where it stands too (<see cref="HeldTargets.FindFirst"/>): what moves in front of the statement then runs
/// before that selection, and only a kernel on stacks keeps the order of C#.
/// </para>
/// </remarks>
/// <param name="names">The names of the temporaries of the method.</param>
/// <param name="model">A semantic model of the body.</param>
/// <param name="form">Where the temporaries of the method live.</param>
internal sealed class SplitAssignmentBinder(LoweringTempNames names, SemanticModel model, IrSpillForm form)
{
    /// <summary>
    /// The statements that replace <paramref name="statement"/>, the temporaries first; false when the later passes
    /// keep its order as it is.
    /// </summary>
    /// <param name="statement">A statement whose splits are still in its expressions.</param>
    /// <param name="conditional">
    /// The first operator of the statement that holds a split on a branch, which is written out after this, or
    /// <see langword="null"/>. An assignment on its branch, or one that C# evaluates after it, waits until it is
    /// written out.
    /// </param>
    /// <param name="statements">The statements, in the order they run.</param>
    public bool TryBind(StatementSyntax statement, ExpressionSyntax? conditional,
        out ImmutableArray<StatementSyntax> statements)
    {
        var bound = ImmutableArray.CreateBuilder<StatementSyntax>();
        foreach (var node in LoweringSyntax.OwnExpressionNodes(statement))
        {
            if (node is not ExpressionSyntax expression || !IsBound(expression) || !RunsBefore(expression, conditional))
            {
                continue;
            }

            var isFirst = IsEvaluatedFirst(expression);
            if (!isFirst && !Rebinds(expression))
            {
                continue;
            }

            // [WHY] Only the variables of the targets have to be found before the ref assignment of a branch, which
            // moves in front of the statement; what else the expression evaluates waits for the operands before it
            var replacement = isFirst ? Bind(expression, bound) : BindTargetsOnly(expression, bound);
            if (bound.Count > 0)
            {
                return Replace(statement, expression, replacement, bound, out statements);
            }
        }

        statements = default;
        return false;
    }

    /// <summary>
    /// <paramref name="expression"/> with what C# evaluates before one of its splits in temporaries: the targets and
    /// the elements of an assignment, or the elements of a tuple literal; <paramref name="expression"/> itself when it
    /// is neither or keeps its order. The operands of its statement that run before it are evaluated already.
    /// </summary>
    /// <param name="expression">An expression whose splits are still in it.</param>
    /// <param name="prefix">Receives the declarations of the temporaries, which may hold splits.</param>
    public ExpressionSyntax Bind(ExpressionSyntax expression, ImmutableArray<StatementSyntax>.Builder prefix)
    {
        if (!IsBound(expression))
        {
            return expression;
        }

        var count = prefix.Count;
        var bound = expression switch
        {
            AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) =>
                assignment.WithLeft(BindTargets(assignment, prefix))
                    .WithRight(BindElements(assignment.Right, prefix, CountBoundElements(assignment))),
            AssignmentExpressionSyntax compound => compound.WithLeft(BindTargets(compound, prefix)),
            ElementAccessExpressionSyntax element => BindElement(element, prefix),
            TupleExpressionSyntax tuple => BindElements(tuple, prefix, CountBoundElements(tuple)),
            _ => expression
        };
        return prefix.Count == count ? expression : bound;
    }

    /// <summary>
    /// <paramref name="expression"/>, in the value of a <c>??=</c> or after an operand that has not run yet, with only
    /// the targets of an assignment in temporaries, up to the first one that the state machine cannot keep; no element
    /// of a tuple literal and no argument of a call that selects a target is evaluated in front of the statement.
    /// </summary>
    /// <param name="expression">An expression whose splits are still in it.</param>
    /// <param name="prefix">Receives the declarations of the temporaries, which may hold splits.</param>
    public ExpressionSyntax BindTargetsOnly(ExpressionSyntax expression,
        ImmutableArray<StatementSyntax>.Builder prefix)
    {
        if (expression is ElementAccessExpressionSyntax element && Rebinds(element))
        {
            return BindElement(element, prefix);
        }

        if (expression is not AssignmentExpressionSyntax assignment ||
            !BarrierHelper.ContainsWarpPrimitive(assignment) ||
            !(DeconstructionTargets.IsAcceptedOnMaskedStacks(assignment, model) || Rebinds(assignment)))
        {
            return expression;
        }

        var leaves = DeconstructionTargets.Leaves(assignment);
        var arguments = DeconstructionTargets.AsArguments(leaves, assignment.Right);
        var bound = new Dictionary<SyntaxNode, SyntaxNode>(leaves.Length);
        for (var i = 0; i < leaves.Length; i++)
        {
            if (form != IrSpillForm.Stack && IsSelectedByReference(leaves[i], model))
            {
                break;
            }

            bound[leaves[i]] = BindTarget(leaves[i], arguments, i, prefix).WithTriviaFrom(leaves[i]);
        }

        return assignment.WithLeft(assignment.Left.ReplaceNodes(bound.Keys, (leaf, _) => bound[leaf]));
    }

    // Whether the lowering binds expression, which holds a split: an assignment of BindsBeforeValue or a tuple literal,
    // or a form that binds a ref variable again
    private bool IsBound(ExpressionSyntax expression) =>
        expression switch
        {
            AssignmentExpressionSyntax assignment => BarrierHelper.ContainsWarpPrimitive(assignment) &&
                                                     (DeconstructionTargets.BindsBeforeValue(assignment, model) ||
                                                      Rebinds(assignment)),
            TupleExpressionSyntax tuple => BarrierHelper.ContainsWarpPrimitive(tuple) &&
                                           !DeconstructionTargets.IsTarget(tuple),
            _ => Rebinds(expression)
        };

    // [WHY] C# finds the variable of a target before the value (r.P = (r = ref p).X + S()), and the receiver of an
    // element before its indices (r[(r = ref p).X + S()]), so a ref assignment beside a split makes the order visible.
    // The state machine keeps no ref variable across a split
    private bool Rebinds(ExpressionSyntax expression) =>
        form == IrSpillForm.Stack && expression switch
        {
            AssignmentExpressionSyntax { Left: TupleExpressionSyntax } deconstruction =>
                BarrierHelper.ContainsWarpPrimitive(deconstruction) &&
                RefBindings.HoldsRefAssignment(deconstruction) && HasKnownTargets(deconstruction),
            // The splits of the target alone are those of its elements
            AssignmentExpressionSyntax assignment =>
                BarrierHelper.ContainsWarpPrimitive(assignment.Right) &&
                RefBindings.HoldsRefAssignment(assignment) && HasKnownTargets(assignment),
            ElementAccessExpressionSyntax element =>
                BarrierHelper.ContainsWarpPrimitive(element.ArgumentList) &&
                RefBindings.IsReceiverRebound(element, model),
            _ => false
        };

    private bool HasKnownTargets(AssignmentExpressionSyntax assignment) =>
        DeconstructionTargets.Leaves(assignment)
            .AsStackEnumerable()
            .All(model, static (leaf, m) =>
                DeconstructionTargets.ClassifyRebinding(leaf, m) is not (DeconstructionTargetKind.Unknown
                    or DeconstructionTargetKind.Nested));

    private ExpressionSyntax BindElement(ElementAccessExpressionSyntax element,
        ImmutableArray<StatementSyntax>.Builder prefix) =>
        LocationPartSpiller.SpillElement(element, model, part => Spill(part, prefix),
            variable => BindReference(variable, variable, prefix));

    /// <summary>
    /// Whether nothing that C# evaluates before <paramref name="expression"/>, which holds a split, in its statement
    /// could see what it does or change what it reads: its parts may then be evaluated in front of the statement,
    /// before a split on one branch of an operator is moved there. An expression in <c>checked(...)</c> or
    /// <c>unchecked(...)</c> is not: its parts would leave the overflow context. Neither is one under a node that
    /// <see cref="WarpInstructionRewriter.EvaluatesOperandsInOrder"/> does not list, such as an object initializer,
    /// unless it is the operand that the node always evaluates first (<see cref="IsFirstOperand"/>).
    /// </summary>
    private bool IsEvaluatedFirst(ExpressionSyntax expression)
    {
        var own = ExpressionEffects.Of(expression, model);
        var writes = own.Writes;
        // [WHY] The other threads run before the split ends, so memory may change whatever the expression writes itself
        writes.Memory = true;
        var effects = new ExpressionEffects(own.Reads, writes, own.MayThrow);
        for (SyntaxNode child = expression;
             child.Parent is { } parent and not (StatementSyntax or ArrowExpressionClauseSyntax
                 or AnonymousFunctionExpressionSyntax);
             child = parent)
        {
            if (IsFirstOperand(child, parent))
            {
                continue;
            }

            // [WHY] A kind of node that does not evaluate each operand once, in order, is one the walk cannot reason
            // about: a branch (??, ??=, &&, ||, an arm of a switch expression, the member after ?.), checked(...), an
            // initializer, which runs after the constructor, and every kind that is not listed
            if (!WarpInstructionRewriter.EvaluatesOperandsInOrder(parent))
            {
                return false;
            }

            // The targets of an outer assignment of the binder are bound already: it comes first in the walk. The state
            // machine leaves one that is selected by reference in the statement
            if (parent is AssignmentExpressionSyntax outer && child == outer.Right &&
                DeconstructionTargets.BindsBeforeValue(outer, model))
            {
                if (MustPrecede(outer, effects))
                {
                    return false;
                }

                continue;
            }

            foreach (var earlier in parent.ChildNodes())
            {
                if (earlier == child)
                {
                    break;
                }

                // The initializer of an earlier declarator declares a variable, which stays in the statement
                if (earlier is VariableDeclaratorSyntax || MustPrecede(earlier, effects, model))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="parent"/>, which does not evaluate each operand once, always evaluates
    /// <paramref name="child"/>, exactly once and before its other operands: the condition of <c>?:</c>, the left
    /// operand of <c>??</c>, <c>??=</c>, <c>&amp;&amp;</c> and <c>||</c>, the receiver of <c>?.</c>, and the operand of
    /// <c>switch</c>, <c>is</c> and <c>with</c>.
    /// </summary>
    private static bool IsFirstOperand(SyntaxNode child, SyntaxNode parent) => parent switch
    {
        ConditionalExpressionSyntax conditional => child == conditional.Condition,
        BinaryExpressionSyntax binary => child == binary.Left,
        AssignmentExpressionSyntax assignment => assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression) &&
                                                 child == assignment.Left,
        ConditionalAccessExpressionSyntax access => child == access.Expression,
        SwitchExpressionSyntax selection => child == selection.GoverningExpression,
        IsPatternExpressionSyntax pattern => child == pattern.Expression,
        WithExpressionSyntax copy => child == copy.Expression,
        _ => false
    };

    // Whether a target that the state machine leaves in the statement has to be selected before what has the effects
    private bool MustPrecede(AssignmentExpressionSyntax assignment, in ExpressionEffects effects)
    {
        if (form == IrSpillForm.Stack)
        {
            return false;
        }

        foreach (var leaf in DeconstructionTargets.Leaves(assignment))
        {
            if (IsSelectedByReference(leaf, model) &&
                ExpressionEffects.OfAssignmentTarget(leaf, model).MustPrecede(effects))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MustPrecede(SyntaxNode earlier, in ExpressionEffects effects, SemanticModel model)
    {
        foreach (var node in earlier.DescendantNodesAndSelf(static n => n is not ExpressionSyntax))
        {
            if (node is ExpressionSyntax written && EvaluatedPart(written, model) is { } operand &&
                ExpressionEffects.Of(operand, model).MustPrecede(effects))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What <paramref name="written"/>, a node of an expression, evaluates itself: the receiver of the name of an
    /// instance method, nothing for a type, a namespace or the name of another method, and any other expression whole.
    /// </summary>
    public static ExpressionSyntax? EvaluatedPart(ExpressionSyntax written, SemanticModel model) => written switch
    {
        SimpleNameSyntax =>
            model.GetSymbol(written) is ITypeSymbol or INamespaceSymbol or IMethodSymbol ? null : written,
        TypeSyntax => null,
        MemberAccessExpressionSyntax access => model.GetSymbol(access) switch
        {
            ITypeSymbol or INamespaceSymbol or IMethodSymbol { IsStatic: true, ReducedFrom: null } => null,
            IMethodSymbol => EvaluatedPart(access.Expression, model),
            _ => written
        },
        _ => written
    };

    private static bool Replace(StatementSyntax statement, ExpressionSyntax expression, ExpressionSyntax replacement,
        ImmutableArray<StatementSyntax>.Builder bound, out ImmutableArray<StatementSyntax> statements)
    {
        bound.Add(statement.ReplaceNode(expression, replacement));
        statements = bound.ToImmutable();
        return true;
    }

    private static bool RunsBefore(ExpressionSyntax expression, ExpressionSyntax? conditional) =>
        conditional == null || expression.Contains(conditional) ||
        (!conditional.Contains(expression) && expression.SpanStart < conditional.SpanStart);

    // The first target that stays where it stands, with every target after it. The stack form keeps references, so
    // there is none
    private HeldTarget FindFirstHeld(AssignmentExpressionSyntax assignment,
        ImmutableArray<ExpressionSyntax> leaves)
    {
        var hasReference = leaves
            .AsStackEnumerable()
            .Any(model, static (leaf, m) => IsSelectedByReference(leaf, m));
        if (form == IrSpillForm.Stack || !hasReference)
        {
            return new HeldTarget(leaves.Length, BindsArguments: false);
        }

        return HeldTargets.FindFirst(assignment, model) ??
               throw new InvalidOperationException(
                   $"An assignment with a target selected by reference maps to no source: {assignment}.");
    }

    // The number of elements of the value, from the left, that may run before a split: the stack form has selected the
    // targets by then
    private int CountBoundElements(AssignmentExpressionSyntax assignment) =>
        form == IrSpillForm.Stack
            ? int.MaxValue
            : HeldTargets.FindFirstElementInPlace(assignment, model);

    // [WHY] The literal that an assignment deconstructs is visited after it as an expression of its own. The elements
    // that the assignment left in the statement stay there then too
    private int CountBoundElements(TupleExpressionSyntax tuple)
    {
        if (DeconstructionTargets.FindDeconstructionOf(tuple) is not { } assignment || !IsBound(assignment))
        {
            return int.MaxValue;
        }

        var count = CountBoundElements(assignment);
        if (count == int.MaxValue)
        {
            return count;
        }

        // A literal under a cast is one element of the whole one, whose own elements the assignment did not visit
        var element = DeconstructionTargets.Elements(assignment.Right)
            .AsStackEnumerable()
            .IndexOf(tuple, static (value, literal) => value.Contains(literal));
        return element >= 0 && element < count ? int.MaxValue : 0;
    }

    private static bool IsSelectedByReference(ExpressionSyntax leaf, SemanticModel model) =>
        DeconstructionTargets.Classify(leaf, model) is DeconstructionTargetKind.Reference
            or DeconstructionTargetKind.SetterOfReference;

    // The left side of the assignment with the targets that a split follows bound by their kind, from left to right
    private ExpressionSyntax BindTargets(AssignmentExpressionSyntax assignment,
        ImmutableArray<StatementSyntax>.Builder prefix)
    {
        var leaves = DeconstructionTargets.Leaves(assignment);
        var isValueSplit = BarrierHelper.ContainsWarpPrimitive(assignment.Right);
        var last = isValueSplit ? leaves.Length : FindLastSplit(leaves) + 1;
        // [WHY] A target bound in front of the statement would run before the selection of a held target before it,
        // which C# makes first, so the targets after a held one stay where they stand too
        var held = FindFirstHeld(assignment, leaves);
        var count = Math.Min(last, held.Index);
        // The leaves and the value as the arguments of a call: what runs after a leaf may write what it reads
        var arguments = DeconstructionTargets.AsArguments(leaves, assignment.Right);
        var bound = new Dictionary<SyntaxNode, SyntaxNode>(count + 1);
        var checksFirst = HasVisibleElementBeforeSplit(assignment);
        for (var i = 0; i < count; i++)
        {
            if (!IsSplitAfterSelection(i))
            {
                continue;
            }

            var location = BindTarget(leaves[i], arguments, i, prefix);
            // [WHY] A deconstruction checks the null and the bounds of an array element where it evaluates the target
            // (C# spec: every target is evaluated before any element), but the bound location stays in the statement,
            // after the elements. A reference that nothing reads makes the check without a read of the element; in a
            // block of its own no split is in its scope, so the state machine does not hoist it
            if (checksFirst && IsInArrayElement(leaves[i]))
            {
                var check = ImmutableArray.CreateBuilder<StatementSyntax>(1);
                BindReference(location, leaves[i], check);
                prefix.Add(SyntaxFactory.Block(check));
            }

            bound[leaves[i]] = location.WithTriviaFrom(leaves[i]);
        }

        // [WHY] Only the call of a held target has to wait: C# evaluates its arguments before the split too
        if (held.BindsArguments && count < last && IsSplitAfterSelection(count))
        {
            bound[leaves[count]] = SpillSelection(leaves[count], arguments, count, prefix, firstSelectionOnly: true)
                .WithTriviaFrom(leaves[count]);
        }

        return assignment.Left.ReplaceNodes(bound.Keys, (leaf, _) => bound[leaf]);

        // On the state machine, a target whose only splits are arguments of the call that selects it has none after the
        // selection: the hoisting takes them out of the call
        bool IsSplitAfterSelection(int i) =>
            i < last - 1 || isValueSplit || form == IrSpillForm.Stack ||
            FindSelectingCall(leaves[i]) is not { } call ||
            leaves[i].DescendantNodesAndSelf()
                .AsStackEnumerable()
                .Any(call, static (node, selecting) => node is InvocationExpressionSyntax split &&
                                                       BarrierHelper.IsWarpPrimitive(split) &&
                                                       !selecting.ArgumentList.Contains(split));
    }

    // Whether an element that runs in front of the last split of a tuple literal writes memory or may throw, so that an
    // exception of a target after it would come too late
    private bool HasVisibleElementBeforeSplit(AssignmentExpressionSyntax assignment)
    {
        if (assignment.Left.UnwrapParentheses() is not TupleExpressionSyntax)
        {
            return false;
        }

        var elements = DeconstructionTargets.Elements(assignment.Right);
        var lastSplit = FindLastSplit(elements);
        for (var i = 0; i < lastSplit; i++)
        {
            var effects = EffectsOfElement(elements[i]);
            if (effects.Writes.Memory || effects.MayThrow)
            {
                return true;
            }
        }

        return false;
    }

    // Whether target is an element of an array, or a field in one: a[i], a[i].F
    private bool IsInArrayElement(ExpressionSyntax target) => target.UnwrapParentheses() switch
    {
        ElementAccessExpressionSyntax element => model.GetTypeSymbol(element.Expression) is IArrayTypeSymbol,
        MemberAccessExpressionSyntax member => model.GetSymbol(member) is IFieldSymbol { IsStatic: false } &&
                                               IsInArrayElement(member.Expression),
        _ => false
    };

    // An argument that reads nothing (ThreadIndex.X) is the same after the split: it needs no field in the frame
    private ExpressionSyntax SpillSelection(ExpressionSyntax target, SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index, ImmutableArray<StatementSyntax>.Builder prefix, bool firstSelectionOnly) =>
        LocationPartSpiller.SpillSelection(target, arguments, index, model,
            part => ExpressionEffects.Of(part, model).IsEmpty ? part : Spill(part, prefix), firstSelectionOnly);

    // The call that selects the variable that the target is, or is a member or an element of: Slot(a, i).F[k]
    private static InvocationExpressionSyntax? FindSelectingCall(ExpressionSyntax target) => target switch
    {
        InvocationExpressionSyntax call => call,
        ParenthesizedExpressionSyntax parenthesized => FindSelectingCall(parenthesized.Expression),
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
            FindSelectingCall(suppressed.Operand),
        MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member =>
            FindSelectingCall(member.Expression),
        ElementAccessExpressionSyntax element => FindSelectingCall(element.Expression),
        _ => null
    };

    private ExpressionSyntax BindTarget(ExpressionSyntax leaf, SeparatedSyntaxList<ArgumentSyntax> arguments, int index,
        ImmutableArray<StatementSyntax>.Builder prefix)
    {
        var kind = DeconstructionTargets.ClassifyRebinding(leaf, model);
        switch (kind)
        {
            // Nothing to evaluate, but the ref variable it goes through may be bound to another one after it
            case DeconstructionTargetKind.InPlace:
            case DeconstructionTargetKind.ValueParts:
                return SpillParts(leaf);
            // Selected again after the split, by what is bound here: an element of a span that nothing after it writes,
            // or what a call names by its arguments. A ref conditional that is not held gives the same variable
            case DeconstructionTargetKind.Reference or DeconstructionTargetKind.SetterOfReference
                when form != IrSpillForm.Stack:
                return SelectsElement(leaf) ? SpillParts(leaf)
                    : FindSelectingCall(leaf) != null
                        ? SpillSelection(leaf, arguments, index, prefix, firstSelectionOnly: false)
                        : leaf;
            case DeconstructionTargetKind.SetterOfReference:
                return SpillParts(BindSelected(leaf, prefix));
            case DeconstructionTargetKind.Reference:
                // An index of an element of the selected variable runs after the variable is selected: it may split
                var location = BarrierHelper.ContainsWarpPrimitive(leaf)
                    ? SpillParts(BindSelected(leaf, prefix))
                    : leaf;
                return BindReference(location, leaf, prefix);
            default:
                throw new InvalidOperationException(
                    $"An assignment target of kind {kind} has no lowering: {leaf.Kind()}.");
        }

        ExpressionSyntax SpillParts(ExpressionSyntax location) => LocationPartSpiller.SpillLocation(
            location, arguments, index, model, part => Spill(part, prefix), laterOnly: true,
            form == IrSpillForm.Stack ? variable => BindReference(variable, variable, prefix) : null);
    }

    // The location with the variable in it that a call, a ref property, a ref conditional or a span indexer selects
    // (SpilledArguments.SelectsByReference) bound to a reference: Slot(ref s).F is <reference>.F
    private ExpressionSyntax BindSelected(ExpressionSyntax location, ImmutableArray<StatementSyntax>.Builder prefix) =>
        location switch
        {
            ParenthesizedExpressionSyntax parenthesized =>
                parenthesized.WithExpression(BindSelected(parenthesized.Expression, prefix)),
            // x! is the variable x: the setter of Slot(ref s).Prop! is no variable that a reference can name
            PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
                suppressed.WithOperand(BindSelected(suppressed.Operand, prefix)),
            MemberAccessExpressionSyntax member when !ReturnsReference(member) =>
                member.WithExpression(BindSelected(member.Expression, prefix)),
            ElementAccessExpressionSyntax element when !ReturnsReference(element) =>
                element.WithExpression(BindSelected(element.Expression, prefix)),
            _ => BindReference(location, location, prefix)
        };

    // Whether an indexer selects the variable that BindSelected would bind in the location: span[i], span[i].F
    private bool SelectsElement(ExpressionSyntax location) =>
        location switch
        {
            ParenthesizedExpressionSyntax parenthesized => SelectsElement(parenthesized.Expression),
            PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
                SelectsElement(suppressed.Operand),
            MemberAccessExpressionSyntax member => !ReturnsReference(member) && SelectsElement(member.Expression),
            ElementAccessExpressionSyntax element => ReturnsReference(element) || SelectsElement(element.Expression),
            _ => false
        };

    private bool ReturnsReference(ExpressionSyntax access) =>
        model.GetSymbol(access) is IPropertySymbol { RefKind: not RefKind.None };

    // ref var __curius_ref_temp_<n> = ref <location>;  and the name in its place. A reference that a pass bound is
    // never bound to another variable
    private ExpressionSyntax BindReference(ExpressionSyntax location, ExpressionSyntax origin,
        ImmutableArray<StatementSyntax>.Builder prefix)
    {
        if (RefLocals.IsCompilerMade(location))
        {
            return location;
        }

        var name = names.NextReference();
        prefix.Add(LoweringSyntax.DeclareReference(name, location.WithoutTrivia(), origin, model.Compilation,
            RefBindings.IsReadOnlyReference(origin, model)));
        return LoweringSyntax.ReferenceTo(name, origin, model.Compilation);
    }

    // The value with every element of a tuple literal that an element with a split follows evaluated into a temporary,
    // unless it can be read after the split (SpilledArguments), up to the number of elements. [WHY] A temporary runs
    // in front of every element that stays, so an element that C# evaluates after one that stays moves only when their
    // order cannot be seen
    private ExpressionSyntax BindElements(ExpressionSyntax value, ImmutableArray<StatementSyntax>.Builder prefix,
        int count)
    {
        var elements = DeconstructionTargets.Elements(value);
        if (elements.IsEmpty)
        {
            return value;
        }

        var arguments = SyntaxFactory.SeparatedList(ImmutableArray.CreateRange(elements,
            static element => SyntaxFactory.Argument(element.WithoutTrivia())));
        var lastSplit = FindLastSplit(elements);
        var bound = new Dictionary<SyntaxNode, SyntaxNode>();
        var kept = default(ExpressionEffects);
        for (var i = 0; i < Math.Min(lastSplit, count); i++)
        {
            var element = elements[i];
            var effects = EffectsOfElement(element);
            if (!SpilledArguments.CanStayInPlace(element, arguments, i, model, laterOnly: true) &&
                KeepsTypeInTemporary(element) && KeepsDeclarations(element) && !kept.MustPrecede(effects))
            {
                bound[element] = Spill(element, prefix);
            }
            else
            {
                kept = kept.Union(effects);
            }
        }

        return value.ReplaceNodes(bound.Keys, (element, _) => bound[element]);
    }

    // [WHY] The other threads run before a split ends, so memory may change whatever the element writes itself
    private ExpressionEffects EffectsOfElement(ExpressionSyntax element)
    {
        var effects = ExpressionEffects.Of(element, model);
        if (!BarrierHelper.ContainsWarpPrimitive(element))
        {
            return effects;
        }

        var writes = effects.Writes;
        writes.Memory = true;
        return new ExpressionEffects(effects.Reads, writes, mayThrow: true);
    }

    // [WHY] The state machine declares an out variable of an element where the element stands: a temporary would leave the
    // statement, which may read the variable, without it
    private bool KeepsDeclarations(ExpressionSyntax element) =>
        form == IrSpillForm.Stack ||
        !element.DescendantNodes()
            .AsStackEnumerable()
            .Any(static node => node is SingleVariableDesignationSyntax);

    // Whether a variable holds the value as the literal does: the element has a type of its own (default, null and
    // new() take the one of the target), and C# converts it implicitly. [WHY] The type that a temporary takes is the
    // converted one, and a cast of the whole literal, ((byte, int))(x, S()), converts x explicitly
    private bool KeepsTypeInTemporary(ExpressionSyntax element) =>
        model.GetTypeSymbol(element) is { } type &&
        model.GetConvertedTypeSymbol(element) is var converted &&
        (converted == null || SymbolEqualityComparer.Default.Equals(type, converted) ||
         model.Compilation.ClassifyCommonConversion(type, converted).IsImplicit);

    // The index of the last expression that holds a split, or -1
    private static int FindLastSplit(ImmutableArray<ExpressionSyntax> expressions)
    {
        for (var i = expressions.Length - 1; i >= 0; i--)
        {
            if (BarrierHelper.ContainsWarpPrimitive(expressions[i]))
            {
                return i;
            }
        }

        return -1;
    }

    // var __curius_<kind>_temp_<n> = <expression>;  and the name in its place. [WHY] A call that is a split itself
    // takes the name that WarpInstructionRewriter gives it, so that pass leaves the call at the top of the statement.
    // [WHY] A conditional operator with a split on a branch has one temporary, the one its if assigns, and is declared
    // under that name when it is not written out yet. Nothing writes a temporary after its declaration (or that if), so
    // it is never copied into another one: a statement that comes back to the binder would get a new copy every time
    private ExpressionSyntax Spill(ExpressionSyntax expression, ImmutableArray<StatementSyntax>.Builder prefix)
    {
        var compilation = model.Compilation;
        var operand = expression.UnwrapParentheses();
        if (LoweringSyntax.IsTemporary(operand))
        {
            return operand.WithTriviaFrom(expression);
        }

        var split = operand is InvocationExpressionSyntax invocation && BarrierHelper.IsWarpPrimitive(invocation)
            ? invocation
            : null;
        var isConditional = ConditionalEvaluationRewriter.HoldsSplitOnABranch(operand);
        var name = isConditional ? names.NextCondition() :
            split == null ? names.NextArgument() :
            BarrierHelper.IsSuspendingCall(split) ? names.NextCall() : names.NextWarp();
        prefix.Add(LoweringSyntax.DeclareTemporary(
            name,
            (split ?? expression).WithoutTrivia().WithSpilledTypeSpanFrom(expression, compilation),
            expression,
            compilation,
            split == null && !isConditional
                ? [new SyntaxAnnotation(LoweringAnnotations.ArgumentTempAnnotationKind)]
                : []));
        return LoweringSyntax.TemporaryNamed(name, expression, compilation).WithTriviaFrom(expression);
    }
}
