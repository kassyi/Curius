using Kassyi.Curius.Compiler.Ir.Splitting;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Evaluates into temporaries what C# evaluates before a split point (a warp shuffle, a call that suspends) of an
/// assignment or a tuple literal, before any pass moves the split in front of its statement. It handles the statements
/// that the split pass of the IR leaves to the syntax passes: a deconstruction, <c>??=</c>, an assignment of a
/// user-defined <c>&amp;&amp;</c> or <c>||</c>, and a tuple literal.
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
/// a[i] ??= S(i = 3);             →   var i0 = i; if (a[i0] == null) { a[i0] = S(i = 3); }
/// Slot(ref s) = l &amp;&amp; S();       →   ref var r = ref Slot(ref s); r = l &amp;&amp; S();
/// </code>
/// <para>
/// A reference is bound only where the form keeps one across a split (the stack models). On the state machine a target
/// that a reference selects stays in place, and so does every target after it when what moves in front of the statement
/// could change the selection: the analyzer checks those against what moves, or reports the assignment (CURI0062). Both
/// take the first such target from <see cref="FrameUnholdableSplitContexts.FindFirstHeldTarget"/>.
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

            if (expression is AssignmentExpressionSyntax assignment &&
                assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression))
            {
                // One whose value is used is reported (CURI0062)
                if (statement is not ExpressionStatementSyntax { Expression: var whole } || whole != assignment)
                {
                    continue;
                }

                var target = BindTargets(assignment, bound);
                if (KeepsTargetAcrossValue(assignment))
                {
                    bound.Add(AssignWhenNull(target, assignment.Right).WithTriviaFrom(statement));
                    statements = bound.ToImmutable();
                    return true;
                }

                if (bound.Count > 0)
                {
                    return Replace(statement, assignment, assignment.WithLeft(target), bound, out statements);
                }

                continue;
            }

            if (!IsEvaluatedFirst(expression, model))
            {
                continue;
            }

            var replacement = Bind(expression, bound);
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
    /// is neither or keeps its order. The operands of its statement that run before it are evaluated already. A
    /// <c>??=</c> stays as it is: only a statement of its own is written out (<see cref="TryBind"/>).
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
                assignment.WithLeft(BindTargets(assignment, prefix)).WithRight(BindElements(assignment.Right, prefix)),
            TupleExpressionSyntax tuple => BindElements(tuple, prefix),
            _ => expression
        };
        return prefix.Count == count ? expression : bound;
    }

    // Whether the lowering binds expression, which holds a split: an assignment of BindsBeforeValue or a tuple literal
    private bool IsBound(ExpressionSyntax expression) =>
        expression switch
        {
            AssignmentExpressionSyntax assignment => BarrierHelper.ContainsWarpPrimitive(assignment) &&
                                                     DeconstructionTargets.BindsBeforeValue(assignment, model),
            TupleExpressionSyntax tuple => BarrierHelper.ContainsWarpPrimitive(tuple) &&
                                           !DeconstructionTargets.IsTarget(tuple),
            _ => false
        };

    /// <summary>
    /// Whether nothing that C# evaluates before <paramref name="expression"/>, which holds a split, in its statement
    /// could see what it does or change what it reads: its parts may then be evaluated in front of the statement,
    /// before a split on one branch of an operator is moved there.
    /// </summary>
    public static bool IsEvaluatedFirst(ExpressionSyntax expression, SemanticModel model)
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
            switch (parent)
            {
                // A branch: evaluated only when the operator selects it
                case BinaryExpressionSyntax coalesce when
                    coalesce.IsKind(SyntaxKind.CoalesceExpression) && child == coalesce.Right:
                case AssignmentExpressionSyntax whenNull when
                    whenNull.IsKind(SyntaxKind.CoalesceAssignmentExpression) && child == whenNull.Right:
                case SwitchExpressionArmSyntax:
                case ConditionalAccessExpressionSyntax access when child == access.WhenNotNull:
                    return false;
                // The targets of an outer assignment of the binder are bound already: it comes first in the walk
                case AssignmentExpressionSyntax outer when
                    child == outer.Right && DeconstructionTargets.BindsBeforeValue(outer, model):
                    continue;
            }

            foreach (var earlier in parent.ChildNodes())
            {
                if (earlier == child)
                {
                    break;
                }

                // The initializer of an earlier declarator declares a variable, which stays in the statement
                if (earlier is VariableDeclaratorSyntax || InterferesWith(earlier, effects, model))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool InterferesWith(SyntaxNode earlier, in ExpressionEffects effects, SemanticModel model)
    {
        foreach (var node in earlier.DescendantNodesAndSelf(static n => n is not ExpressionSyntax))
        {
            if (node is ExpressionSyntax operand && ExpressionEffects.Of(operand, model).InterferesWith(effects))
            {
                return true;
            }
        }

        return false;
    }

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

    // Whether the value of a ??= holds a split and the form keeps what selects its target across it: a target that is
    // held stays a ??= on the state machine, which the analyzer reports
    private bool KeepsTargetAcrossValue(AssignmentExpressionSyntax assignment) =>
        BarrierHelper.ContainsWarpPrimitive(assignment.Right) &&
        CountBoundTargets(assignment, DeconstructionTargets.Leaves(assignment)) > 0;

    // The number of targets, from the left, whose parts are evaluated before a split. The stack form keeps references,
    // so it is all of them there; the state machine leaves the first held target and those after it where they stand
    private int CountBoundTargets(AssignmentExpressionSyntax assignment, ImmutableArray<ExpressionSyntax> leaves)
    {
        var hasReference = leaves
            .AsStackEnumerable()
            .Any(model, static (leaf, m) => IsSelectedByReference(leaf, m));
        if (form == IrSpillForm.Stack || !hasReference)
        {
            return leaves.Length;
        }

        return FrameUnholdableSplitContexts.FindFirstHeldTarget(assignment, model) ??
               throw new InvalidOperationException(
                   $"An assignment with a target selected by reference maps to no source: {assignment}.");
    }

    private static bool IsSelectedByReference(ExpressionSyntax leaf, SemanticModel model) =>
        DeconstructionTargets.Classify(leaf, model) is DeconstructionTargetKind.Reference
            or DeconstructionTargetKind.SetterOfReference;

    // [WHY] C# evaluates the value of ??= only when the target is null (C# spec §12.21.4), so a split of the value
    // moves into a branch. The value may write the target itself, so the store does not test it again.
    // if (<target> == null) { <target> = <value>; }
    private static IfStatementSyntax AssignWhenNull(ExpressionSyntax target, ExpressionSyntax value)
    {
        var bare = target.WithoutTrivia();
        return SyntaxFactory.IfStatement(
            SyntaxFactory.BinaryExpression(
                SyntaxKind.EqualsExpression,
                bare,
                SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression)
            ),
            SyntaxFactory.Block(
                SyntaxFactory.ExpressionStatement(
                    SyntaxFactory.AssignmentExpression(
                        SyntaxKind.SimpleAssignmentExpression, bare, value.WithoutTrivia()))
            )
        );
    }

    // The left side of the assignment with the targets that a split follows bound by their kind, from left to right
    private ExpressionSyntax BindTargets(AssignmentExpressionSyntax assignment,
        ImmutableArray<StatementSyntax>.Builder prefix)
    {
        var leaves = DeconstructionTargets.Leaves(assignment);
        var last = BarrierHelper.ContainsWarpPrimitive(assignment.Right)
            ? leaves.Length
            : FindLastSplit(leaves) + 1;
        // [WHY] A target bound in front of the statement would run before the selection of a held target before it,
        // which C# makes first, so the targets after a held one stay where they stand too
        var count = Math.Min(last, CountBoundTargets(assignment, leaves));
        // The leaves and the value as the arguments of a call: what runs after a leaf may write what it reads
        var arguments = DeconstructionTargets.AsArguments(leaves, assignment.Right);
        var bound = new Dictionary<SyntaxNode, SyntaxNode>(count);
        for (var i = 0; i < count; i++)
        {
            bound[leaves[i]] = BindTarget(leaves[i], arguments, i, prefix).WithTriviaFrom(leaves[i]);
        }

        return assignment.Left.ReplaceNodes(bound.Keys, (leaf, _) => bound[leaf]);
    }

    private ExpressionSyntax BindTarget(ExpressionSyntax leaf, SeparatedSyntaxList<ArgumentSyntax> arguments, int index,
        ImmutableArray<StatementSyntax>.Builder prefix)
    {
        var kind = DeconstructionTargets.Classify(leaf, model);
        switch (kind)
        {
            case DeconstructionTargetKind.InPlace:
                return leaf;
            case DeconstructionTargetKind.ValueParts:
                return SpillParts(leaf);
            // An element of a span that nothing after it writes is selected again after the split, by the index that is
            // bound here. A ref conditional that is not held gives the same variable after the split
            case DeconstructionTargetKind.Reference or DeconstructionTargetKind.SetterOfReference
                when form != IrSpillForm.Stack:
                return SelectsElement(leaf) ? SpillParts(leaf) : leaf;
            case DeconstructionTargetKind.SetterOfReference:
                return SpillParts(BindSelected(leaf, prefix));
            case DeconstructionTargetKind.Reference:
                // An index of an element of the selected variable runs after the variable is selected: it may split
                var location = BarrierHelper.ContainsWarpPrimitive(leaf)
                    ? SpillParts(BindSelected(leaf, prefix))
                    : leaf;
                return RefLocals.IsCompilerMade(location) ? location : BindReference(location, leaf, prefix);
            default:
                throw new InvalidOperationException(
                    $"An assignment target of kind {kind} has no lowering: {leaf.Kind()}.");
        }

        ExpressionSyntax SpillParts(ExpressionSyntax location) => LocationPartSpiller.SpillLocation(
            location, arguments, index, model, part => Spill(part, prefix), laterOnly: true);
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

    // ref var __curius_ref_temp_<n> = ref <location>;  and the name in its place
    private IdentifierNameSyntax BindReference(ExpressionSyntax location, ExpressionSyntax origin,
        ImmutableArray<StatementSyntax>.Builder prefix)
    {
        var name = names.NextReference();
        prefix.Add(LoweringSyntax.DeclareReference(name, location.WithoutTrivia(), origin, model.Compilation));
        return LoweringSyntax.ReferenceTo(name, origin, model.Compilation);
    }

    // The value with every element of a tuple literal that an element with a split follows evaluated into a temporary,
    // unless it can be read after the split (SpilledArguments)
    private ExpressionSyntax BindElements(ExpressionSyntax value, ImmutableArray<StatementSyntax>.Builder prefix)
    {
        if (GetTupleLiteral(value) is not { } tuple)
        {
            return value;
        }

        var elements = DeconstructionTargets.Leaves(tuple);
        var arguments = SyntaxFactory.SeparatedList(ImmutableArray.CreateRange(elements,
            static element => SyntaxFactory.Argument(element.WithoutTrivia())));
        var lastSplit = FindLastSplit(elements);
        var bound = new Dictionary<SyntaxNode, SyntaxNode>();
        for (var i = 0; i < lastSplit; i++)
        {
            if (!SpilledArguments.CanStayInPlace(elements[i], arguments, i, model, laterOnly: true))
            {
                bound[elements[i]] = Spill(elements[i], prefix);
            }
        }

        return value.ReplaceNodes(bound.Keys, (element, _) => bound[element]);
    }

    // A tuple literal inside parentheses, x! and casts, whose conversions run after its elements
    private static TupleExpressionSyntax? GetTupleLiteral(ExpressionSyntax value) => value switch
    {
        TupleExpressionSyntax tuple => tuple,
        ParenthesizedExpressionSyntax parenthesized => GetTupleLiteral(parenthesized.Expression),
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
            GetTupleLiteral(suppressed.Operand),
        CastExpressionSyntax cast => GetTupleLiteral(cast.Expression),
        _ => null
    };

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
    // takes the name that WarpInstructionRewriter gives it, so that pass leaves the call at the top of the statement
    private IdentifierNameSyntax Spill(ExpressionSyntax expression, ImmutableArray<StatementSyntax>.Builder prefix)
    {
        var compilation = model.Compilation;
        var split = expression.UnwrapParentheses() is InvocationExpressionSyntax invocation &&
                    BarrierHelper.IsWarpPrimitive(invocation)
            ? invocation
            : null;
        var name = split == null ? names.NextArgument() :
            BarrierHelper.IsSuspendingCall(split) ? names.NextCall() : names.NextWarp();
        prefix.Add(LoweringSyntax.DeclareTemporary(
            name,
            (split ?? expression).WithoutTrivia().WithSpilledTypeSpanFrom(expression, compilation),
            expression,
            compilation,
            split == null ? [new SyntaxAnnotation(LoweringAnnotations.ArgumentTempAnnotationKind)] : []));
        return SyntaxFactory.IdentifierName(name)
            .WithSpilledTypeSpanFrom(expression, compilation)
            .WithTriviaFrom(expression);
    }
}
