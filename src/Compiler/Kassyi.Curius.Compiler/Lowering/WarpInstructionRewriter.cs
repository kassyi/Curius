using Kassyi.Curius.Compiler.Ir.Splitting;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Hoists nested warp-level primitives and calls to device functions that may suspend into standalone statements, so that
/// the state machine can split on them.
/// </summary>
/// <param name="semanticModel">
/// A semantic model of the compilation, which tells whether a later argument of a suspending call or a warp shuffle
/// writes the variable that an earlier one reads (<see cref="ExpressionEffects"/>) and which arguments are constant.
/// Without it, the arguments are compared by name and only literals count as constant.
/// </param>
/// <param name="names">
/// The names of the temporaries of the method, shared with the other passes that declare temporaries; a new set when
/// omitted.
/// </param>
public class WarpInstructionRewriter(SemanticModel? semanticModel = null, LoweringTempNames? names = null)
    : CSharpSyntaxRewriter, IBlockLoweringPass
{
    private readonly SemanticModel? _semanticModel = semanticModel;
    private readonly LoweringTempNames _names = names ?? new LoweringTempNames();

    private SplitAssignmentBinder? _binder;

    /// <summary>
    /// Where the temporaries of the method live. A reference that an assignment target selects is bound to a local only
    /// on the stack models: the frame of a state machine cannot hold it across a split.
    /// </summary>
    internal IrSpillForm Form { get; init; } = IrSpillForm.Frame;

    // Made on the first use, when Form is set
    private SplitAssignmentBinder? Binder =>
        _semanticModel == null ? null : _binder ??= new SplitAssignmentBinder(_names, _semanticModel, Form);

    /// <summary>Rewrites expressions containing warp primitives by hoisting them into prior statements.</summary>
    public BlockSyntax Rewrite(BlockSyntax block) => (BlockSyntax)Visit(block);

    public override SyntaxNode VisitBlock(BlockSyntax node) => node.WithStatements(RewriteStatements(node.Statements));

    public override SyntaxNode VisitSwitchSection(SwitchSectionSyntax node)
    {
        // [WHY] The temporaries stay directly in the section, which the C++ braces (TranspileSwitchSection). A block
        // around them would end the C# scope of the section's locals, which another section may use (#795).
        return node.WithStatements(RewriteStatements(node.Statements));
    }

    // [WHY] A temporary lands right before its statement in the same list, so it stays in the scope of loop variables
    // and is evaluated on every iteration of the enclosing loop.
    private SyntaxList<StatementSyntax> RewriteStatements(SyntaxList<StatementSyntax> statements)
    {
        var newStatements = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count);

        foreach (var original in statements)
        {
            // [WHY] A statement the split pass of the IR wrote out has nothing left to hoist
            if (original.HasAnnotations(LoweringAnnotations.IrLoweredAnnotationKind))
            {
                newStatements.Add(original);
                continue;
            }

            var hoistedAssignments = ImmutableArray.CreateBuilder<StatementSyntax>();
            var statement = StoreDiscardedResult(original);

            // Rewrite the statement and capture any hoisted warp instructions
            var rewrittenStatement =
                new StatementRewriter(this, statement, hoistedAssignments).Visit(statement) as StatementSyntax
                ?? throw new InvalidOperationException("Warp instruction hoisting removed a statement.");

            newStatements.AddRange(hoistedAssignments);
            newStatements.Add(rewrittenStatement);
        }

        return SyntaxFactory.List(newStatements);
    }

    // [WHY] The state machine of a device function that returns a value always writes the result through a target, so a
    // call statement that discards the value gets a temporary to write it to.
    private StatementSyntax StoreDiscardedResult(StatementSyntax statement) =>
        statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } &&
        BarrierHelper.IsValueReturningSuspendingCall(call)
            ? LoweringSyntax.DeclareTemporary(
                    _names.NextCall(),
                    call.WithoutTrivia().WithSpilledTypeSpanFrom(call, _semanticModel?.Compilation),
                    call,
                    _semanticModel?.Compilation)
                .WithTriviaFrom(statement)
            : statement;

    // Whether C# evaluates each operand of node exactly once, in the order they are visited. A kind that is not listed
    // is taken as one that does not: an arm of a switch expression, the member after ?., an object initializer. So is
    // checked(...) and unchecked(...), whose operands would leave the overflow context
    internal static bool EvaluatesOperandsInOrder(SyntaxNode node) => node switch
    {
        StatementSyntax or VariableDeclaratorSyntax or EqualsValueClauseSyntax or ArgumentSyntax or
            BaseArgumentListSyntax => true,
        // The variable of an earlier declarator is declared in the statement, so nothing after it may move in front
        VariableDeclarationSyntax declaration => declaration.Variables.Count == 1,
        AssignmentExpressionSyntax assignment => !assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression),
        BinaryExpressionSyntax binary => !binary.IsKind(SyntaxKind.CoalesceExpression,
            SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression),
        ParenthesizedExpressionSyntax or CastExpressionSyntax or PrefixUnaryExpressionSyntax or
            PostfixUnaryExpressionSyntax or TupleExpressionSyntax or InvocationExpressionSyntax or
            MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or
            BaseObjectCreationExpressionSyntax or RefExpressionSyntax => true,
        // The elements of stackalloc T[] { ... }, in order; the size of an array is in its type, which is not listed
        StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax or
            ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax => true,
        InitializerExpressionSyntax initializer => initializer.IsKind(SyntaxKind.ArrayInitializerExpression),
        _ => false
    };

    private class StatementRewriter(
        WarpInstructionRewriter parent,
        StatementSyntax rootStatement,
        ImmutableArray<StatementSyntax>.Builder hoistedAssignments)
        : CSharpSyntaxRewriter
    {
        // Whether C# evaluates what is visited exactly once, after _earlier: every node around it, up to the statement, is
        // one of EvaluatesOperandsInOrder
        private bool _isInOrder = true;

        // What the statement still evaluates before the visited expression: the operands on its left, as their visit left
        // them (a hoisted split is its temporary). A target is evaluated to its location only
        private readonly List<(ExpressionSyntax Operand, bool IsTarget)> _earlier = [];

        // Nested statement lists hoist into their own scope instead of in front of the root statement
        public override SyntaxNode VisitBlock(BlockSyntax node) => parent.VisitBlock(node);

        public override SyntaxNode VisitSwitchSection(SwitchSectionSyntax node) => parent.VisitSwitchSection(node);

        // A loop header is evaluated in every iteration, not once in front of the loop. LoopRewriter flattens a loop whose
        // header holds a warp primitive, and the second hoisting pass then finds the header in the flat statement list.
        public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node) =>
            node.WithStatement(VisitLoopBody(node.Statement));

        public override SyntaxNode? VisitDoStatement(DoStatementSyntax node) =>
            node.WithStatement(VisitLoopBody(node.Statement));

        public override SyntaxNode? VisitForStatement(ForStatementSyntax node) =>
            node.WithStatement(VisitLoopBody(node.Statement));

        private StatementSyntax VisitLoopBody(StatementSyntax body) =>
            Visit(body) as StatementSyntax ??
            throw new InvalidOperationException("Warp instruction hoisting removed a loop body.");

        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            // An embedded statement without braces ('for (...) x += Shuffle(...);') has no list for the temporary
            if (node is StatementSyntax statement and not BlockSyntax &&
                statement != rootStatement &&
                statement.Parent is not (BlockSyntax or SwitchSectionSyntax or LabeledStatementSyntax) &&
                BarrierHelper.ContainsWarpPrimitive(statement))
            {
                return parent.VisitBlock(SyntaxFactory.Block(statement));
            }

            var isOuterInOrder = _isInOrder;
            var start = _earlier.Count;
            _isInOrder &= node == null || EvaluatesOperandsInOrder(node);
            var visited = base.Visit(node);
            _isInOrder = isOuterInOrder;
            if (visited is ExpressionSyntax operand)
            {
                KeepInStatement(start, operand);
            }

            return visited;
        }

        // Replaces the operands from start on, which are parts of operand or its form before a spill, with operand
        private void KeepInStatement(int start, ExpressionSyntax operand, bool isTarget = false)
        {
            _earlier.RemoveRange(start, _earlier.Count - start);
            if ((parent._semanticModel is { } model ? SplitAssignmentBinder.EvaluatedPart(operand, model) : operand)
                is { } evaluated)
            {
                _earlier.Add((evaluated, isTarget));
            }
        }

        private ExpressionSyntax VisitOperand(ExpressionSyntax operand) =>
            Visit(operand) as ExpressionSyntax
            ?? throw new InvalidOperationException("Warp instruction hoisting removed an operand.");

        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var model = parent._semanticModel;
            var op = model?.GetSafeOperation(node) as IInvocationOperation;
            var isWarpPrimitive = BarrierHelper.IsWarpPrimitive(node);
            var hasNestedSplitArg = HasNestedWarpPrimitiveArgument(node);

            InvocationExpressionSyntax visitedNode;
            if (SpilledArguments.IsStructInstanceDeviceFunctionCall(op) &&
                op is not null &&
                (isWarpPrimitive || hasNestedSplitArg))
            {
                visitedNode = VisitStructInvocationInOrder(node, op, isWarpPrimitive);
            }
            else if (isWarpPrimitive && hasNestedSplitArg)
            {
                visitedNode = VisitArgumentsInOrder(node);
            }
            else
            {
                // First, visit children to handle nested warp instructions (e.g., WarpShuffle(WarpShuffle(x)))
                var visited = base.VisitInvocationExpression(node);
                if (visited is not InvocationExpressionSyntax visitedInvocation)
                {
                    return visited;
                }

                if (!BarrierHelper.IsWarpPrimitive(visitedInvocation))
                {
                    return visitedInvocation;
                }

                // [WHY] A shuffle is split as well: its value is published before the state boundary and read again
                // after it, together with the other arguments in parameter order (#788)
                visitedNode = SpillArguments(visitedInvocation);
            }

            if (!BarrierHelper.IsWarpPrimitive(visitedNode))
            {
                return visitedNode;
            }

            var isSuspendingCall = BarrierHelper.IsSuspendingCall(visitedNode);

            switch (node.Parent)
            {
                // If it's already a statement, no need to hoist (e.g. SyncWarp or a standalone WarpShuffle)
                case ExpressionStatementSyntax:
                // If it's already perfectly hoisted, skip
                case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax vd } when
                    vd.Identifier.Text.StartsWith(CuriusInternalNames.Lowering.WarpTempPrefix,
                        StringComparison.Ordinal) ||
                    vd.Identifier.Text.StartsWith(CuriusInternalNames.Lowering.CallTempPrefix,
                        StringComparison.Ordinal):

                    return visitedNode;
            }

            var tempName = isSuspendingCall ? parent._names.NextCall() : parent._names.NextWarp();
            var compilation = parent._semanticModel?.Compilation;

            // Create: var <temp> = <invocation>;
            hoistedAssignments.Add(LoweringSyntax.DeclareTemporary(
                tempName,
                visitedNode.WithSpilledTypeSpanFrom(node, compilation),
                node,
                compilation));

            return LoweringSyntax.TemporaryNamed(tempName, node, compilation).WithTriviaFrom(visitedNode);
        }

        // [WHY] ConditionalEvaluationRewriter binds an assignment or a tuple literal that nothing in its statement runs
        // before. One that follows another operand comes here with its splits, after the splits of that operand were
        // hoisted
        public override SyntaxNode? VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            var assignment = Bind(node) as AssignmentExpressionSyntax ?? node;
            var start = _earlier.Count;
            var target = VisitOperand(assignment.Left);
            KeepInStatement(start, target, isTarget: node.IsKind(SyntaxKind.SimpleAssignmentExpression));
            var value = VisitOperand(assignment.Right);
            return assignment.WithLeft(target).WithRight(value);
        }

        public override SyntaxNode? VisitTupleExpression(TupleExpressionSyntax node) =>
            Bind(node) is TupleExpressionSyntax bound ? base.VisitTupleExpression(bound) : node;

        // r[(r = ref p).X + S()]: C# finds the receiver before the index that binds r again
        public override SyntaxNode? VisitElementAccessExpression(ElementAccessExpressionSyntax node) =>
            Bind(node) is ElementAccessExpressionSyntax bound ? base.VisitElementAccessExpression(bound) : node;

        // The expression with what C# evaluates before its splits in temporaries, whose own splits are hoisted as well
        private ExpressionSyntax Bind(ExpressionSyntax expression)
        {
            if (parent.Binder is not { } binder)
            {
                return expression;
            }

            // [WHY] A split moves in front of the statement wherever it stands (#3130, #3172). What else the expression
            // evaluates moves there only where that is known to change nothing: C# always evaluates it, and no operand
            // that stays in the statement and runs before it interferes with it
            var prefix = ImmutableArray.CreateBuilder<StatementSyntax>();
            var names = parent._names.Fork();
            var bound = _isInOrder ? binder.Bind(expression, prefix) : expression;
            if (!_isInOrder || !IsIndependentOfEarlier(prefix))
            {
                parent._names.Adopt(names);
                prefix.Clear();
                bound = binder.BindTargetsOnly(expression, prefix);
            }

            hoistedAssignments.AddRange(parent.RewriteStatements(SyntaxFactory.List(prefix)));
            return bound;
        }

        // Whether the declared temporaries evaluate the same in front of the operands that stay in the statement and run
        // before them (ExpressionEffects.MustPrecede). A temporary of a split alone is left out: the split is hoisted in
        // any case
        private bool IsIndependentOfEarlier(ImmutableArray<StatementSyntax>.Builder prefix)
        {
            if (prefix.Count == 0 || _earlier.Count == 0)
            {
                return true;
            }

            if (parent._semanticModel is not { } model)
            {
                return false;
            }

            foreach (var statement in prefix)
            {
                if (statement is not LocalDeclarationStatementSyntax
                    {
                        Declaration.Variables: [{ Initializer.Value: { } value }]
                    })
                {
                    return false;
                }

                if (value is InvocationExpressionSyntax call && BarrierHelper.IsWarpPrimitive(call))
                {
                    continue;
                }

                var moved = ExpressionEffects.Of(value, model);
                foreach (var (operand, isTarget) in _earlier)
                {
                    if (isTarget
                            ? MustTargetPrecede(operand, moved, model)
                            : ExpressionEffects.Of(operand, model).MustPrecede(moved))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool MustTargetPrecede(ExpressionSyntax target, in ExpressionEffects moved,
            SemanticModel model)
        {
            foreach (var leaf in DeconstructionTargets.LeavesOfTarget(target))
            {
                if (ExpressionEffects.OfAssignmentTarget(leaf, model).MustPrecede(moved))
                {
                    return true;
                }
            }

            return false;
        }

        // [WHY] C# evaluates the left operand before the right one, so a split hoisted out of the right operand would
        // run before the left operand and miss what it writes (#1535). The left operand is evaluated once into a
        // temporary first, in front of the split, unless it can be read after it (SpilledArguments).
        // <spilled left> <op> <right with its splits hoisted>
        public override SyntaxNode? VisitBinaryExpression(BinaryExpressionSyntax node)
        {
            var start = _earlier.Count;
            var left = VisitOperand(node.Left);
            if (BarrierHelper.ContainsWarpPrimitive(node.Right) &&
                SpilledArguments.IsSpilledLeftOperand(node, parent._semanticModel))
            {
                // A left operand that is itself a hoisted call is already its temporary
                left = BarrierHelper.ContainsWarpPrimitive(node.Left) && left is IdentifierNameSyntax
                    ? left
                    : Spill(left);
                KeepInStatement(start, left);
            }

            return node.WithLeft(left).WithRight(VisitOperand(node.Right));
        }

        private static bool HasNestedWarpPrimitiveArgument(InvocationExpressionSyntax call) =>
            call.ArgumentList.Arguments
                .AsStackEnumerable()
                .Any(static argument => BarrierHelper.ContainsWarpPrimitive(argument));

        private static int FindLastSplitArgumentIndex(SeparatedSyntaxList<ArgumentSyntax> arguments)
        {
            for (var i = arguments.Count - 1; i >= 0; i--)
            {
                if (BarrierHelper.ContainsWarpPrimitive(arguments[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        private static SeparatedSyntaxList<ArgumentSyntax> SliceArguments(
            SeparatedSyntaxList<ArgumentSyntax> arguments,
            int count)
        {
            if (count >= arguments.Count)
            {
                return arguments;
            }

            var builder = ImmutableArray.CreateBuilder<ArgumentSyntax>(count);
            for (var i = 0; i < count; i++)
            {
                builder.Add(arguments[i]);
            }

            return SyntaxFactory.SeparatedList(builder);
        }

        // [WHY] C# evaluates the receiver (operand 0) of a struct instance call before any argument, and copies a
        // readonly variable for a non-readonly method before evaluating the arguments (C# §12.6.6.1). When an argument
        // holds a split, the receiver (or its location parts) is evaluated and spilled before visiting the arguments so
        // hoisted splits land after the receiver and its defensive copy; for non-splitting calls, every argument before
        // the last split-holding argument is also spilled in order so hoisted splits run after earlier arguments.
        // <spilled receiver or location parts>.<method>(<arguments>)
        private InvocationExpressionSyntax VisitStructInvocationInOrder(
            InvocationExpressionSyntax call,
            IInvocationOperation op,
            bool spillArguments)
        {
            var written = call.ArgumentList.Arguments;
            var lastSplitArgIndex = spillArguments ? written.Count - 1 : FindLastSplitArgumentIndex(written);
            var effectiveWritten = !spillArguments && lastSplitArgIndex >= 0
                ? SliceArguments(written, lastSplitArgIndex + 1)
                : written;
            var laterOnly = !spillArguments;
            var start = _earlier.Count;
            var expression = VisitStructReceiver(call.Expression, op, effectiveWritten, laterOnly);
            KeepInStatement(start, expression);
            var arguments = written;
            for (var i = 0; i < arguments.Count; i++)
            {
                start = _earlier.Count;
                var visited = Visit(arguments[i]) as ArgumentSyntax
                              ?? throw new InvalidOperationException("Warp instruction hoisting removed an argument.");
                var rewritten = spillArguments || i < lastSplitArgIndex
                    ? SpillArgument(effectiveWritten, i, visited, laterOnly)
                    : visited;
                KeepInStatement(start, rewritten.Expression);
                arguments = arguments.Replace(arguments[i], rewritten);
            }

            return call
                .WithExpression(expression)
                .WithArgumentList(call.ArgumentList.WithArguments(arguments));
        }

        // var __curius_arg_temp_<n> = <receiver>; __curius_arg_temp_<n>.<method>(...)   (value or copy receiver)
        // <location with __curius_arg_temp_<n> parts>.<method>(...)                        (address receiver)
        // <spilled ptr>-><method>(...)                                                     (pointer-arrow receiver)
        private ExpressionSyntax VisitStructReceiver(
            ExpressionSyntax expression,
            IInvocationOperation op,
            SeparatedSyntaxList<ArgumentSyntax> written,
            bool laterOnly)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    return parenthesized.WithExpression(
                        VisitStructReceiver(parenthesized.Expression, op, written, laterOnly));
                case SimpleNameSyntax when op.Instance is not null &&
                                           ReadOnlyReceivers.IsReadOnlyVariable(op.Instance) &&
                                           !op.TargetMethod.IsReadOnly:
                {
                    // var __curius_arg_temp_<n> = this; __curius_arg_temp_<n>.<method>(...)
                    var spilledThis = Spill(SyntaxFactory.ThisExpression().WithOriginalSpanFrom(expression));
                    return SyntaxFactory.MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        spilledThis,
                        (SimpleNameSyntax)expression.WithoutTrivia()
                    ).WithOriginalSpanFrom(expression).WithTriviaFrom(expression);
                }
                case MemberAccessExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.PointerMemberAccessExpression
                } pointerAccess:
                {
                    var visitedPtr = Visit(pointerAccess.Expression) as ExpressionSyntax
                                     ?? throw new InvalidOperationException(
                                         "Warp instruction hoisting removed a receiver.");
                    if (BarrierHelper.ContainsWarpPrimitive(pointerAccess.Expression) &&
                        visitedPtr is IdentifierNameSyntax)
                    {
                        return pointerAccess.WithExpression(visitedPtr);
                    }

                    var spilledPtr = SpilledArguments.CanStayInPlace(
                        pointerAccess.Expression, written, -1, parent._semanticModel, laterOnly)
                        ? visitedPtr
                        : Spill(visitedPtr);
                    return pointerAccess.WithExpression(spilledPtr);
                }
                case MemberAccessExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
                } access:
                {
                    var visitedReceiver = Visit(access.Expression) as ExpressionSyntax
                                          ?? throw new InvalidOperationException(
                                              "Warp instruction hoisting removed a receiver.");
                    if (BarrierHelper.ContainsWarpPrimitive(access.Expression) &&
                        visitedReceiver is IdentifierNameSyntax)
                    {
                        return access.WithExpression(visitedReceiver);
                    }

                    var isCopyOrValue = SpilledArguments.IsCopiedOrValueReceiver(op);
                    var rewrittenReceiver = isCopyOrValue
                        ? Spill(visitedReceiver)
                        : LocationPartSpiller.SpillLocation(
                            visitedReceiver, written, -1, parent._semanticModel, Spill, laterOnly);
                    return access.WithExpression(rewrittenReceiver);
                }
                default:
                    return Visit(expression) as ExpressionSyntax
                           ?? throw new InvalidOperationException("Warp instruction hoisting removed a receiver.");
            }
        }

        // [WHY] C# evaluates the arguments in the order written, so an argument that holds a suspending call or a shuffle
        // runs after the arguments before it and before the ones after it. Hoisting the nested call first (the children
        // before the call) would run it before the earlier arguments are evaluated, which then see what it wrote. Each
        // argument is hoisted and evaluated once in turn instead, so the nested call lands between them (#788 review).
        // <invocation>(<spilled argument 0>, <nested call temp>, ...)
        private InvocationExpressionSyntax VisitArgumentsInOrder(InvocationExpressionSyntax call)
        {
            var expression = Visit(call.Expression) as ExpressionSyntax
                             ?? throw new InvalidOperationException("Warp instruction hoisting removed a callee.");
            // [WHY] Whether an argument stays in place is decided on the arguments as written, as the liveness of the
            // cross-barrier rules decides it (SpilledArguments): an earlier argument already replaced by its temporary
            // would no longer show what it writes
            var written = call.ArgumentList.Arguments;
            var arguments = written;
            for (var i = 0; i < arguments.Count; i++)
            {
                var start = _earlier.Count;
                var visited = Visit(arguments[i]) as ArgumentSyntax
                              ?? throw new InvalidOperationException("Warp instruction hoisting removed an argument.");
                var spilled = SpillArgument(written, i, visited);
                KeepInStatement(start, spilled.Expression);
                arguments = arguments.Replace(arguments[i], spilled);
            }

            return call
                .WithExpression(expression)
                .WithArgumentList(call.ArgumentList.WithArguments(arguments));
        }

        // [WHY] A suspended call is executed again on every resume, and a warp shuffle reads its arguments on both sides of
        // its state boundary, so each argument must evaluate to the same value: an argument with side effects or one that
        // reads memory other threads change is evaluated once, before the call, in the order written (named arguments
        // too, whatever their parameter order).
        private InvocationExpressionSyntax SpillArguments(InvocationExpressionSyntax call)
        {
            var arguments = call.ArgumentList.Arguments;
            var spilledArguments = ImmutableArray.CreateBuilder<ArgumentSyntax>(arguments.Count);
            var changed = false;
            for (var i = 0; i < arguments.Count; i++)
            {
                var argument = arguments[i];
                var spilled = SpillArgument(arguments, i, argument);
                changed |= spilled != argument;
                spilledArguments.Add(spilled);
            }

            return changed
                ? call.WithArgumentList(call.ArgumentList.WithArguments(
                    SyntaxFactory.SeparatedList(spilledArguments, arguments.GetSeparators())))
                : call;
        }

        // arguments are the arguments as written, which decide what stays in place (SpilledArguments); argument is the one
        // at index with its nested calls already hoisted
        private ArgumentSyntax SpillArgument(SeparatedSyntaxList<ArgumentSyntax> arguments, int index,
            ArgumentSyntax argument, bool laterOnly = false)
        {
            if (argument.Expression is DeclarationExpressionSyntax
                {
                    Designation: SingleVariableDesignationSyntax designation
                } declarationExpression)
            {
                // 'out int x' declares a local that the callee writes on its last resume, so it is declared before the
                // call. The declarator and the reference keep the span of the designation, which names the local.
                var (declaration, reference) = LoweringSyntax.DeclareOutVariable(declarationExpression, designation);
                hoistedAssignments.Add(declaration);
                return argument.WithExpression(reference);
            }

            var model = parent._semanticModel;
            if (SpilledArguments.IsPassedByReference(argument, model))
            {
                // The reference itself must stay a variable, so only what selects it is evaluated once
                return argument.WithExpression(
                    LocationPartSpiller.SpillLocation(argument.Expression, arguments, index, model, Spill, laterOnly));
            }

            // [WHY] A constant expression stays in place like a literal: it keeps its implicit constant conversion
            // ('Half / 2' to a uint parameter), which a variable lacks
            return SpilledArguments.CanStayInPlace(argument.Expression, arguments, index, model, laterOnly)
                ? argument
                : argument.WithExpression(Spill(argument.Expression));
        }

        private IdentifierNameSyntax Spill(ExpressionSyntax expression)
        {
            var tempName = parent._names.NextArgument();
            var compilation = parent._semanticModel?.Compilation;
            hoistedAssignments.Add(LoweringSyntax.DeclareTemporary(
                tempName,
                expression.WithoutTrivia().WithSpilledTypeSpanFrom(expression, compilation),
                expression,
                compilation,
                new SyntaxAnnotation(LoweringAnnotations.ArgumentTempAnnotationKind)));
            return LoweringSyntax.TemporaryNamed(tempName, expression, compilation).WithTriviaFrom(expression);
        }
    }
}

