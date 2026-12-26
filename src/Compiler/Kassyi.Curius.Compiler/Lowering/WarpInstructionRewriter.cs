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

    /// <summary>
    /// Where the temporaries of the method live. A reference that a deconstruction target selects is bound to a local
    /// only on the stack models: the frame of a state machine cannot hold it across a split.
    /// </summary>
    internal IrSpillForm Form { get; init; } = IrSpillForm.Frame;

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

    private static bool IsWarpPrimitive(InvocationExpressionSyntax inv) =>
        BarrierHelper.IsWarpShuffle(inv) || BarrierHelper.IsSuspendingCall(inv);

    private static bool ContainsWarpPrimitive(SyntaxNode node) =>
        node.DescendantNodes()
            .AsStackEnumerable()
            .Any(static descendant => descendant is InvocationExpressionSyntax inv && IsWarpPrimitive(inv));

    private class StatementRewriter(
        WarpInstructionRewriter parent,
        StatementSyntax rootStatement,
        ImmutableArray<StatementSyntax>.Builder hoistedAssignments)
        : CSharpSyntaxRewriter
    {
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
                ContainsWarpPrimitive(statement))
            {
                return parent.VisitBlock(SyntaxFactory.Block(statement));
            }

            return base.Visit(node);
        }

        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var model = parent._semanticModel;
            var op = model?.GetSafeOperation(node) as IInvocationOperation;
            var isWarpPrimitive = IsWarpPrimitive(node);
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

                if (!IsWarpPrimitive(visitedInvocation))
                {
                    return visitedInvocation;
                }

                // [WHY] A shuffle is split as well: its value is published before the state boundary and read again
                // after it, together with the other arguments in parameter order (#788)
                visitedNode = SpillArguments(visitedInvocation);
            }

            if (!IsWarpPrimitive(visitedNode))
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

            return SyntaxFactory.IdentifierName(tempName)
                .WithSpilledTypeSpanFrom(node, compilation)
                .WithTriviaFrom(visitedNode);
        }

        // [WHY] C# evaluates the parts of every target of a deconstruction from left to right before the value and
        // stores after it, so a split hoisted out of the value would run before them: an array or an index that the
        // value writes, a span or a reference that it reassigns, or a later target that holds a split of its own. Each
        // target is bound by its kind (DeconstructionTargets) before the value is visited; the splits land in order.
        // <bound target 0>, ..., <bound target n> = <value with its splits hoisted>
        public override SyntaxNode? VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            // A target without a lowering (a setter of a variable that a call selects) stays as it was: the analyzer
            // reports it as CURI0062, and throwing here would drop the output of the whole generator (CS8785)
            var model = parent._semanticModel;
            if (model is not null && RebindsAroundSplit(node))
            {
                return VisitRebindingAssignment(node, model);
            }

            if (model is null || !node.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
                node.Left is not TupleExpressionSyntax targets || !ContainsWarpPrimitive(node))
            {
                return base.VisitAssignmentExpression(node);
            }

            var leaves = DeconstructionTargets.Leaves(targets);
            // Beside a ref assignment, a setter on a variable selected by reference is bound as well
            var rebinds = parent.Form == IrSpillForm.Stack && RefBindings.HoldsRefAssignment(node);
            var bindsAll = rebinds
                ? leaves
                    .AsStackEnumerable()
                    .All(model, static (leaf, m) =>
                        DeconstructionTargets.IsBound(leaf) ||
                        DeconstructionTargets.ClassifyRebinding(leaf, m) != DeconstructionTargetKind.Unknown
                    )
                : DeconstructionTargets.BindsBeforeValue(node, model);
            if (!bindsAll)
            {
                return base.VisitAssignmentExpression(node);
            }

            // The leaves and the value as the arguments of a call: what a leaf may read after the next ones are bound
            var arguments = DeconstructionTargets.AsArguments(leaves, node.Right);
            var bound = new Dictionary<SyntaxNode, SyntaxNode>(leaves.Length);
            // [WHY] The state machine leaves a reference target in place (BindReference), where it runs after every
            // split of the statement. Binding a later target in front of the statement would run it before that
            // reference, which may write what it reads ((El(a, i++), b[i + S()])), so the later targets stay in place
            // too and keep their C# order with the reference
            var afterReferenceInPlace = false;
            for (var i = 0; i < leaves.Length; i++)
            {
                var kind = rebinds
                    ? DeconstructionTargets.ClassifyRebinding(leaves[i], model)
                    : DeconstructionTargets.Classify(leaves[i], model);
                if (afterReferenceInPlace || (rebinds && DeconstructionTargets.IsBound(leaves[i])))
                {
                    bound[leaves[i]] = VisitTarget(leaves[i]);
                    continue;
                }

                afterReferenceInPlace = kind == DeconstructionTargetKind.Reference && parent.Form != IrSpillForm.Stack;
                bound[leaves[i]] = BindTarget(leaves[i], kind, arguments, i, model);
            }

            var right = Visit(node.Right) as ExpressionSyntax
                        ?? throw new InvalidOperationException("Warp instruction hoisting removed the value.");
            var boundTargets = targets.ReplaceNodes(leaves, (leaf, _) => bound[leaf].WithTriviaFrom(leaf));
            return node.WithLeft(boundTargets).WithRight(right);
        }

        // An assignment whose value holds a split, and whose target or value binds a ref variable to another variable. The
        // split pass of the IR binds the target of such an assignment itself; what reaches this pass is a target it does
        // not plan (a setter)
        private bool RebindsAroundSplit(AssignmentExpressionSyntax node) =>
            parent.Form == IrSpillForm.Stack && node.Left is not TupleExpressionSyntax &&
            IsOrContainsWarpPrimitive(node.Right) && RefBindings.HoldsRefAssignment(node);

        // [WHY] C# finds the variable of the target before the value (r.P = (r = ref p).X + S()), as it does for each
        // target of a deconstruction, so the target is bound by the same rule
        private SyntaxNode? VisitRebindingAssignment(AssignmentExpressionSyntax node, SemanticModel model)
        {
            var kind = DeconstructionTargets.ClassifyRebinding(node.Left, model);
            if (kind == DeconstructionTargetKind.Unknown)
            {
                return base.VisitAssignmentExpression(node);
            }

            var arguments = DeconstructionTargets.AsArguments([node.Left], node.Right);
            var target = BindTarget(node.Left, kind, arguments, 0, model);
            var value = Visit(node.Right) as ExpressionSyntax
                        ?? throw new InvalidOperationException("Warp instruction hoisting removed the value.");
            return node.WithLeft(target.WithTriviaFrom(node.Left)).WithRight(value);
        }

        // The target at index of arguments (DeconstructionTargets.AsArguments), bound by its kind before the value
        private ExpressionSyntax BindTarget(ExpressionSyntax target, DeconstructionTargetKind kind,
            SeparatedSyntaxList<ArgumentSyntax> arguments, int index, SemanticModel model) =>
            LocationPartSpiller.BindTarget(target, kind, arguments, index, model, Spill, VisitTarget, BindReference);

        // [WHY] C# finds the receiver of an element before its indices (r[(r = ref p).X + S()] is an element of the
        // variable that r named first), so a split hoisted out of an index must not take the ref assignment before it
        public override SyntaxNode? VisitElementAccessExpression(ElementAccessExpressionSyntax node) =>
            parent is { Form: IrSpillForm.Stack, _semanticModel: { } model } &&
            ContainsWarpPrimitive(node.ArgumentList) && RefBindings.IsReceiverRebound(node, model)
                ? LocationPartSpiller.BindElement(node, model, Spill, VisitTarget, BindReference)
                : base.VisitElementAccessExpression(node);

        // A target of a deconstruction, or a part of one, with its splits hoisted
        private ExpressionSyntax VisitTarget(ExpressionSyntax target) =>
            Visit(target) as ExpressionSyntax
            ?? throw new InvalidOperationException("Warp instruction hoisting removed a target.");

        // ref var __curius_ref_<n> = ref <target>;  and the use of it in the target's place. Only where the form keeps
        // a reference in a local (the stack models); the state machine leaves the target in place
        private ExpressionSyntax BindReference(ExpressionSyntax visited, ExpressionSyntax original) =>
            parent.Form == IrSpillForm.Stack ? DeclareReference(visited, original) : visited;

        private IdentifierNameSyntax DeclareReference(ExpressionSyntax visited, ExpressionSyntax original)
        {
            var name = parent._names.NextReference();
            var compilation = parent._semanticModel?.Compilation;
            hoistedAssignments.Add(
                LoweringSyntax.DeclareReference(name, visited.WithoutTrivia(), original, compilation,
                    parent._semanticModel is { } model && RefBindings.IsReadOnlyReference(original, model)));
            return LoweringSyntax.ReferenceTo(name, original, compilation);
        }

        // [WHY] C# evaluates the left operand before the right one, so a split hoisted out of the right operand would
        // run before the left operand and miss what it writes (#1535). The left operand is evaluated once into a
        // temporary first, in front of the split, unless it can be read after it (SpilledArguments).
        // <spilled left> <op> <right with its splits hoisted>
        public override SyntaxNode? VisitBinaryExpression(BinaryExpressionSyntax node)
        {
            if (!IsOrContainsWarpPrimitive(node.Right) ||
                !SpilledArguments.IsSpilledLeftOperand(node, parent._semanticModel))
            {
                return base.VisitBinaryExpression(node);
            }

            var left = Visit(node.Left) as ExpressionSyntax
                       ?? throw new InvalidOperationException("Warp instruction hoisting removed an operand.");
            // A left operand that is itself a hoisted call is already its temporary
            var spilledLeft = IsOrContainsWarpPrimitive(node.Left) && left is IdentifierNameSyntax ? left : Spill(left);
            var right = Visit(node.Right) as ExpressionSyntax
                        ?? throw new InvalidOperationException("Warp instruction hoisting removed an operand.");
            return node.WithLeft(spilledLeft).WithRight(right);
        }

        // [WHY] C# copies the operand of 'with' and evaluates the values in the order written, so a split hoisted out of
        // a value must run after the operand and the earlier values (#991). The split pass of the IR plans the same
        // for the statements it writes; this one is for the statements it leaves
        public override SyntaxNode? VisitWithExpression(WithExpressionSyntax node)
        {
            if (!ContainsWarpPrimitive(node.Initializer))
            {
                return base.VisitWithExpression(node);
            }

            var operand = Visit(node.Expression) as ExpressionSyntax
                          ?? throw new InvalidOperationException("Warp instruction hoisting removed an operand.");
            return node
                .WithExpression(KeepsItsValue(node.Expression, node.Initializer.Expressions, 0) ? operand : Spill(operand))
                .WithInitializer(VisitMembersInOrder(node.Initializer));
        }

        public override SyntaxNode? VisitObjectCreationExpression(ObjectCreationExpressionSyntax node) =>
            VisitCreation(node) ?? base.VisitObjectCreationExpression(node);

        public override SyntaxNode?
            VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node) =>
            VisitCreation(node) ?? base.VisitImplicitObjectCreationExpression(node);

        // [WHY] C# runs the constructor before the values of the initializer, so it runs into a temporary first:
        // var t = new S(<args>);  (t with { <members with their splits hoisted> })
        // Null for a creation that needs none of it, which the caller visits as any other expression
        private ExpressionSyntax? VisitCreation(BaseObjectCreationExpressionSyntax node)
        {
            if (parent._semanticModel is not { } model || node.Initializer is not { } members ||
                !ContainsWarpPrimitive(members) || !ConstructorOrder.RunsApartFromInitializer(node, model))
            {
                return null;
            }

            var constructed = Visit(LoweringSyntax.WithoutInitializer(node)) as ExpressionSyntax
                              ?? throw new InvalidOperationException("Warp instruction hoisting removed a creation.");
            var assigned = LoweringSyntax.AssignMembers(Spill(constructed), VisitMembersInOrder(members), node,
                model.Compilation);
            return SyntaxFactory.ParenthesizedExpression(assigned)
                .WithSpilledTypeSpanFrom(node, model.Compilation)
                .WithTriviaFrom(node);
        }

        // Every value before the last one that holds a split is evaluated before it, unless it gives the same after it
        private InitializerExpressionSyntax VisitMembersInOrder(InitializerExpressionSyntax initializer)
        {
            var members = initializer.Expressions;
            var last = members.Count - 1;
            while (last >= 0 && !ContainsWarpPrimitive(members[last]))
            {
                last--;
            }

            for (var i = 0; i <= last; i++)
            {
                if (members[i] is not AssignmentExpressionSyntax assignment)
                {
                    continue;
                }

                var value = Visit(assignment.Right) as ExpressionSyntax
                            ?? throw new InvalidOperationException("Warp instruction hoisting removed a value.");
                var staysInPlace = i == last ||
                                   (IsOrContainsWarpPrimitive(assignment.Right) && value is IdentifierNameSyntax) ||
                                   KeepsItsValue(assignment.Right, initializer.Expressions, i + 1);
                members = members.Replace(members[i], assignment.WithRight(staysInPlace ? value : Spill(value)));
            }

            return initializer.WithExpressions(members);
        }

        // Whether value may be read after the members from index first on: it reads locals that none of them writes (a
        // constant reads nothing, and in place it keeps its implicit constant conversion)
        private bool KeepsItsValue(ExpressionSyntax value, SeparatedSyntaxList<ExpressionSyntax> members, int first)
        {
            if (parent._semanticModel is not { } model)
            {
                return false;
            }

            var effects = ExpressionEffects.Of(value, model);
            if (effects.Reads.Memory || effects.MayThrow || !effects.Writes.IsEmpty)
            {
                return false;
            }

            for (var i = first; i < members.Count; i++)
            {
                if (members[i] is not AssignmentExpressionSyntax { Right: var later } ||
                    effects.Reads.Overlaps(ExpressionEffects.Of(later, model).Writes))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsOrContainsWarpPrimitive(ExpressionSyntax expression) =>
            (expression is InvocationExpressionSyntax invocation && IsWarpPrimitive(invocation)) ||
            ContainsWarpPrimitive(expression);

        private static bool HasNestedWarpPrimitiveArgument(InvocationExpressionSyntax call) =>
            call.ArgumentList.Arguments
                .AsStackEnumerable()
                .Any(static argument => ContainsWarpPrimitive(argument));

        private static int FindLastSplitArgumentIndex(SeparatedSyntaxList<ArgumentSyntax> arguments)
        {
            for (var i = arguments.Count - 1; i >= 0; i--)
            {
                if (ContainsWarpPrimitive(arguments[i]))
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
            var expression = VisitStructReceiver(call.Expression, op, effectiveWritten, laterOnly);
            var arguments = written;
            for (var i = 0; i < arguments.Count; i++)
            {
                var visited = Visit(arguments[i]) as ArgumentSyntax
                              ?? throw new InvalidOperationException("Warp instruction hoisting removed an argument.");
                var rewritten = spillArguments || i < lastSplitArgIndex
                    ? SpillArgument(effectiveWritten, i, visited, laterOnly)
                    : visited;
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
                    if (IsOrContainsWarpPrimitive(pointerAccess.Expression) && visitedPtr is IdentifierNameSyntax)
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
                    if (IsOrContainsWarpPrimitive(access.Expression) && visitedReceiver is IdentifierNameSyntax)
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
                var visited = Visit(arguments[i]) as ArgumentSyntax
                              ?? throw new InvalidOperationException("Warp instruction hoisting removed an argument.");
                arguments = arguments.Replace(arguments[i], SpillArgument(written, i, visited));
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
            // The arguments as written say how one is passed: the frame keeps the address of the variable
            if (parent.Form == IrSpillForm.Frame && SpilledArguments.ClassifyByReference(arguments[index], model) ==
                ByReferencePassing.HeldAddress)
            {
                return argument.WithExpression(DeclareReference(argument.Expression, arguments[index].Expression));
            }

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
            var type = parent._semanticModel?.GetTypeSymbol(expression);
            hoistedAssignments.Add(LoweringSyntax.MarkHeldRefStruct(
                LoweringSyntax.DeclareTemporary(
                    tempName,
                    expression.WithoutTrivia().WithSpilledTypeSpanFrom(expression, compilation),
                    expression,
                    compilation,
                    new SyntaxAnnotation(LoweringAnnotations.ArgumentTempAnnotationKind)),
                type));
            return FrameHeldRefStructs.Mark(SyntaxFactory.IdentifierName(tempName), type)
                .WithSpilledTypeSpanFrom(expression, compilation)
                .WithTriviaFrom(expression);
        }
    }
}

