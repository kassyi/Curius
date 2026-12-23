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

    /// <summary>
    /// The CURI0062 context of a split after an argument that a call or a property selects by reference.
    /// </summary>
    public static string ReferenceArgumentContext =>
        StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallAfterReferenceArgument);

    /// <summary>What CURI0062 reports: the node it points at, the callee, the placement text and the form.</summary>
    internal readonly record struct Report(SyntaxNode Node, string CalleeName, string Placement,
        StateMachineOnlyForm Form);

    private readonly record struct SplitCall(IInvocationOperation Call, string Placement);

    // What C# evaluates before a split of the same expression, and the form that the split makes with it
    private readonly record struct HeldOperand(IOperation Operation, StateMachineOnlyForm Form);

    // The expression that selects a variable by reference and the values that C# evaluates after it, up to the end of
    // the one that holds the split. ReadsBefore: the target of a compound assignment, which C# reads before the value.
    // RunsOnlyWhenNull: the value of ??=. IsArgument: a ref, out or in argument, not the target of an assignment
    private readonly record struct Selection(ExpressionSyntax? Place, ImmutableArray<IOperation> LaterValues,
        bool ReadsBefore, bool RunsOnlyWhenNull, bool IsArgument)
    {
        public static Selection OfTarget(IAssignmentOperation assignment)
        {
            var syntax = assignment.Syntax as AssignmentExpressionSyntax;
            return new Selection(syntax?.Left, [assignment.Value],
                syntax is not null && !syntax.IsKind(SyntaxKind.SimpleAssignmentExpression),
                syntax is not null && syntax.IsKind(SyntaxKind.CoalesceAssignmentExpression),
                IsArgument: false);
        }

        public static Selection OfArgument(IArgumentOperation argument, ImmutableArray<IOperation> laterValues) =>
            new(argument.Value.Syntax as ExpressionSyntax, laterValues, false, false, IsArgument: true);
    }

    /// <summary>
    /// The report for an assignment whose target is a variable that a call, a property or an indexer selects by
    /// reference (or a field of one) and whose value holds a split, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// [WHY] C# selects the target before it evaluates the value (§12.21.2): <c>GetSlot(i) = Left() &amp;&amp;
    /// Right()</c> calls <c>GetSlot</c> first. The frame cannot keep the reference across the split, so the CPU state
    /// machine would call it after <c>Right</c>.
    /// </remarks>
    public static Report? FindRefReturnTargetSplit(AssignmentExpressionSyntax assignment, SemanticModel model,
        bool buildsCpuPaths)
    {
        if (!HasInvocation(assignment.Right) ||
            model.GetSafeOperation(assignment) is not IAssignmentOperation operation)
        {
            return null;
        }

        return FindTargetSplit(operation, model, buildsCpuPaths) is { } split
            ? new Report(assignment.Left, split.Call.TargetMethod.Name, split.Placement,
                StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue)
            : null;
    }

    /// <summary>
    /// Whether a split of <paramref name="assignment"/> runs only on one branch of an operator (<c>?:</c>, <c>&amp;&amp;</c>,
    /// <c>||</c>, <c>??</c>, <c>?.</c>, a switch expression), in a target or in the value.
    /// </summary>
    public static bool HoldsConditionalSplit(AssignmentExpressionSyntax assignment, SemanticModel model,
        bool buildsCpuPaths)
    {
        foreach (var node in assignment.DescendantNodes())
        {
            if (node is InvocationExpressionSyntax invocation &&
                IsConditionallyEvaluated(invocation, assignment) &&
                model.GetSymbolInfo(invocation).Symbol is IMethodSymbol callee &&
                Splits(callee, model.Compilation, buildsCpuPaths))
            {
                return true;
            }
        }

        return false;
    }

    // Whether an operator between node and root may skip node. The first operand always runs
    private static bool IsConditionallyEvaluated(SyntaxNode node, SyntaxNode root)
    {
        for (var child = node; child != root && child.Parent is { } parent; child = parent)
        {
            var first = parent switch
            {
                ConditionalExpressionSyntax conditional => conditional.Condition,
                BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.LogicalAndExpression,
                    SyntaxKind.LogicalOrExpression, SyntaxKind.CoalesceExpression) => binary.Left,
                ConditionalAccessExpressionSyntax access => access.Expression,
                SwitchExpressionSyntax switchExpression => switchExpression.GoverningExpression,
                AssignmentExpressionSyntax coalesce when coalesce != root &&
                    coalesce.IsKind(SyntaxKind.CoalesceAssignmentExpression) => coalesce.Left,
                _ => child
            };
            if (first != child)
            {
                return true;
            }
        }

        return false;
    }

    // The first split of the value of an assignment whose target is selected by reference
    private static SplitCall? FindTargetSplit(IAssignmentOperation assignment, SemanticModel model,
        bool buildsCpuPaths) =>
        SelectsVariableByReference(assignment.Target, Selection.OfTarget(assignment), model)
            ? FindFirstSplit(assignment.Value, model, buildsCpuPaths)
            : null;

    /// <summary>
    /// The report for <paramref name="invocation"/> when it is a split that another operand of its expression
    /// follows, or <see langword="null"/>: one that evaluates a ref struct value (a span that a call returns, the
    /// receiver of a method of it), an argument that a call or a property selects by reference, or the constructor or
    /// the operand of <c>with</c> of the value whose initializer holds the split.
    /// </summary>
    /// <remarks>
    /// [WHY] <c>data.AsSpan(a).Slice(Shuffle(x), 1)</c> makes the span first. The frame cannot hold a ref struct, so
    /// the split would run before the span is made, and its operands would be evaluated after the split. A ref
    /// struct variable that the user declares is CURI0039's. Only the first split after the value reports, so that a
    /// value followed by two splits is reported once. <c>Combine(ref Slot(i), Reduce())</c> selects the variable first
    /// in the same way, and <c>new Box(log) { Value = Reduce() }</c> runs the constructor first, as
    /// <c>Make(log) with { Value = Reduce() }</c> runs <c>Make</c>.
    /// </remarks>
    public static Report? FindHeldOperand(InvocationExpressionSyntax invocation, SemanticModel model,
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

            if (FindHeldOperand(parent, child, model, buildsCpuPaths) is { } found &&
                IsFirstSplitAfter(parent, found.Operation, child, model, buildsCpuPaths, call))
            {
                if (IsReportedAtAssignmentTarget(parent, child, call, model, buildsCpuPaths))
                {
                    return null;
                }

                // The value of a named or modified argument, not the argument with its name or modifier
                var node = found.Operation switch
                {
                    IArgumentOperation argument => argument.Value.Syntax,
                    IObjectCreationOperation creation => CreationHead(creation.Syntax),
                    var held => held.Syntax
                };
                return new Report(node, call.TargetMethod.Name, split.Placement, found.Form);
            }
        }

        return null;
    }

    // [WHY] One split gets one report: where it is the first split of the value of an enclosing assignment whose target
    // is selected by reference, FindRefReturnTargetSplit reports it at the target, which C# selects before the span
    private static bool IsReportedAtAssignmentTarget(IOperation? parent, IOperation child, IInvocationOperation call,
        SemanticModel model, bool buildsCpuPaths)
    {
        for (; parent != null && !EndsEvaluation(parent); child = parent, parent = parent.Parent)
        {
            if (parent is IAssignmentOperation assignment && child == assignment.Value &&
                FindTargetSplit(assignment, model, buildsCpuPaths)?.Call == call)
            {
                return true;
            }
        }

        return false;
    }

    // The type and the arguments of a creation, without its initializer, which holds the split. A target-typed
    // new(...) has the keyword alone when it has no arguments, so the whole creation stands for it
    private static SyntaxNode CreationHead(SyntaxNode creation) =>
        creation is ObjectCreationExpressionSyntax named ? named.Type : creation;

    // The first child of parent before child that the frame cannot keep: a ref struct value that is not a variable, an
    // argument that is selected by reference, or, when child is an initializer, the creation itself, whose constructor
    // runs first, or the operand of with
    private static HeldOperand? FindHeldOperand(IOperation parent, IOperation child, SemanticModel model,
        bool buildsCpuPaths)
    {
        // [WHY] A call that splits runs again on every resume, so its own by-reference arguments are reported whatever
        // stands after them (SuspendingCallWithByReferenceArgument)
        var reportsReferences = parent is IInvocationOperation suspending &&
                                Splits(suspending.TargetMethod, model.Compilation, buildsCpuPaths);
        foreach (var earlier in parent.ChildOperations)
        {
            if (earlier == child)
            {
                break;
            }

            // The target of an assignment is a variable or a setter call, not a value that an operand holds
            if (parent is IAssignmentOperation assignment && earlier == assignment.Target)
            {
                continue;
            }

            if (IsRefStructValue(earlier))
            {
                return new HeldOperand(earlier, StateMachineOnlyForm.SuspendingCallAfterRefStructValue);
            }

            if (!reportsReferences &&
                earlier is IArgumentOperation { Parameter.RefKind: not RefKind.None } argument &&
                SelectsVariableByReference(argument.Value,
                    Selection.OfArgument(argument, ValuesAfter(parent, earlier, child)), model))
            {
                return new HeldOperand(argument, StateMachineOnlyForm.SuspendingCallAfterReferenceArgument);
            }
        }

        return parent switch
        {
            IObjectCreationOperation { Constructor: { IsImplicitlyDeclared: false } constructor } creation
                when child == creation.Initializer && !ConstructorOrder.IsIndependent(constructor, model) =>
                new HeldOperand(creation, StateMachineOnlyForm.SuspendingCallInInitializerAfterOperand),
            IWithOperation with when child == with.Initializer && DependsOnInitializer(with, model) =>
                new HeldOperand(with.Operand, StateMachineOnlyForm.SuspendingCallInInitializerAfterOperand),
            _ => null
        };
    }

    // Whether the operand of with gives another value, or has its effect at another time, after the split of the
    // initializer than before it: it writes something, may throw, or reads memory, which the other threads may write
    // across the split, or a variable that the initializer writes
    private static bool DependsOnInitializer(IWithOperation with, SemanticModel model)
    {
        if (with.Syntax is not WithExpressionSyntax syntax)
        {
            return true;
        }

        var operand = OperandEffects(with.Operand, syntax.Expression, model);
        // The effects of the whole expression hold those of the initializer, and a write of the operand conflicts with
        // itself there
        var whole = ExpressionEffects.Of(syntax, model);
        var writes = whole.Writes;
        writes.Memory = true;
        return operand.MayThrow || operand.DataInterferesWith(new ExpressionEffects(whole.Reads, writes));
    }

    // The effects of the operand of with. ExpressionEffects counts a member that an initializer sets as a write to
    // memory; here it is part of a new value that nothing else sees, so only the values count when the constructor and
    // the members do no more than copy them
    private static ExpressionEffects OperandEffects(IOperation operand, ExpressionSyntax syntax, SemanticModel model)
    {
        if (operand is not IObjectCreationOperation { Constructor: { } constructor } creation ||
            (!constructor.IsImplicitlyDeclared && !ConstructorOrder.IsIndependent(constructor, model)))
        {
            return ExpressionEffects.Of(syntax, model);
        }

        var effects = default(ExpressionEffects);
        foreach (var argument in creation.Arguments)
        {
            if (argument.Value.Syntax is not ExpressionSyntax value)
            {
                return ExpressionEffects.Of(syntax, model);
            }

            effects = effects.Union(ExpressionEffects.Of(value, model));
        }

        if (creation.Initializer is not { } initializer)
        {
            return effects;
        }

        foreach (var member in initializer.Initializers)
        {
            if (member is not ISimpleAssignmentOperation
                {
                    IsRef: false,
                    Target: IFieldReferenceOperation or IPropertyReferenceOperation,
                    Value: { Syntax: ExpressionSyntax value } memberValue
                } assignment ||
                (assignment.Target is IPropertyReferenceOperation property &&
                 !ExpressionTraps.IsTrapFreeProperty(property.Property)))
            {
                return ExpressionEffects.Of(syntax, model);
            }

            effects = effects.Union(OperandEffects(memberValue, value, model));
        }

        return effects;
    }

    // The children of parent after held, up to last, in the order C# evaluates them
    private static ImmutableArray<IOperation> ValuesAfter(IOperation parent, IOperation held, IOperation last)
    {
        var values = ImmutableArray.CreateBuilder<IOperation>();
        var isAfter = false;
        foreach (var operand in parent.ChildOperations)
        {
            if (isAfter)
            {
                values.Add(operand is IArgumentOperation argument ? argument.Value : operand);
            }

            isAfter |= operand == held;
            if (operand == last)
            {
                break;
            }
        }

        return values.ToImmutable();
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
        // The constructor of a creation runs after its arguments, so only the initializer is after it
        var seen = held == parent;
        foreach (var sibling in parent.ChildOperations)
        {
            seen |= sibling == held;
            if (seen && sibling != held && (held != parent || sibling == lastChild) &&
                FindFirstSplit(sibling, model, buildsCpuPaths) is { } first)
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
    // element, a setter or a tuple element of such a variable. An element of a span that is a variable is the span's
    // own, kept in a local. A ref conditional that the values evaluated after the selection cannot reorder is left
    // alone
    private static bool SelectsVariableByReference(IOperation? target, Selection selection, SemanticModel model) =>
        target switch
        {
            IParenthesizedOperation parenthesized =>
                SelectsVariableByReference(parenthesized.Operand, selection, model),
            ITupleOperation tuple => tuple.Elements
                .AsStackEnumerable()
                .Any((Selection: selection, Model: model), static (element, s) =>
                    SelectsVariableByReference(element, s.Selection, s.Model)),
            IInvocationOperation call => call.TargetMethod.RefKind != RefKind.None &&
                                         !IsStableArgument(call, selection, model),
            IPropertyReferenceOperation { Property.RefKind: not RefKind.None } property =>
                (property.Instance is not { Type.IsRefLikeType: true } || !property.Instance.IsVariable()) &&
                !IsStableArgument(property, selection, model),
            // A setter that a variable selected by reference receives: C# selects the variable before the value. A ref
            // struct value is made before the value as well and the frame cannot keep it
            IPropertyReferenceOperation { Instance: { } instance } =>
                IsRefStructValue(instance) || SelectsVariableByReference(instance, selection, model),
            IFieldReferenceOperation { Field.IsStatic: false, Instance: { } instance } =>
                SelectsVariableByReference(instance, selection, model),
            IInlineArrayAccessOperation inlineArray =>
                SelectsVariableByReference(inlineArray.Instance, selection, model),
            IConditionalOperation { IsRef: true } conditional => !StaysInPlace(conditional, selection, model),
            _ => false
        };

    // An argument that names the same variable after the split: nothing that C# evaluates later writes what selects it.
    // [WHY] Not for the target of an assignment: a compound assignment reads the target before the value
    private static bool IsStableArgument(IOperation place, Selection selection, SemanticModel model)
    {
        if (!selection.IsArgument || !StableSelection.TryGetEffects(place, model, out var effects))
        {
            return false;
        }

        foreach (var later in selection.LaterValues)
        {
            if (later.Syntax is not ExpressionSyntax value ||
                effects.Reads.Overlaps(ExpressionEffects.Of(value, model).Writes))
            {
                return false;
            }
        }

        return true;
    }

    // The whole selection is evaluated after the split, so it stays in place only when that gives what C# gets before
    // the later values. It is made of the operations of IsPlainSelection alone, and reads no memory (another thread may
    // write it across the split) and no variable that the value writes. A variable or an element that a branch names is
    // the same place before and after the split, whatever its value. What else the order decides is left to
    // ValueWritesMemory
    private static bool StaysInPlace(IConditionalOperation conditional, Selection order, SemanticModel model)
    {
        // [WHY] Parentheses and x! have no operation, so the syntax of a value may stand deeper than the assignment or
        // the argument: both are taken from their own operation, not from the parent of the value.
        // The value of ??= runs only when the target is null, so the target must be read before it
        if (conditional.Syntax is not ConditionalExpressionSyntax syntax ||
            order.Place is not { } place ||
            order.RunsOnlyWhenNull ||
            !IsPlainSelection(conditional))
        {
            return false;
        }

        var selection = ExpressionEffects.Of(syntax.Condition, model)
            .Union(PlaceEffects(syntax.WhenTrue, model))
            .Union(PlaceEffects(syntax.WhenFalse, model));
        if (!TryAddMemberPath(conditional, order.ReadsBefore, model, ref selection))
        {
            return false;
        }

        var effects = default(ExpressionEffects);
        var writesMemory = false;
        var trapsOnElementsOnly = true;
        foreach (var later in order.LaterValues)
        {
            if (later.Syntax is not ExpressionSyntax value)
            {
                return false;
            }

            effects = effects.Union(ExpressionEffects.Of(value, model));
            writesMemory |= ValueWritesMemory(value, model);
            trapsOnElementsOnly &= ExpressionTraps.MayTrapOnElementsOnly(value, model);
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
        if ((selection.MayThrow || order.ReadsBefore) && writesMemory)
        {
            return false;
        }

        // C# throws the error of the target and never evaluates the value; after the split the error of the value would
        // come first. [WHY] Two element errors are let through: both are the same error of an index, and refusing them
        // would refuse (c ? ref a[i] : ref b[i]) += Warp.ShuffleSync(mask, a[i], 0). Only the place that is named
        // differs, or the exception when one array is null and the index of the other is out of range
        return !(selection.MayThrow && effects.MayThrow) ||
               (ExpressionTraps.MayTrapOnElementsOnly(place, model) && trapsOnElementsOnly);
    }

    // Adds the members and elements that the target names of the selected variable, (c ? ref u : ref v)[k].F: their
    // indices are evaluated before the value too. Any other operation around the conditional is refused
    private static bool TryAddMemberPath(IConditionalOperation conditional, bool isCompound, SemanticModel model,
        ref ExpressionEffects selection)
    {
        for (var parent = conditional.Parent;
             parent is not (IAssignmentOperation or ITupleOperation or IArgumentOperation);
             parent = parent.Parent)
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
                case CastExpressionSyntax cast when model.GetSymbolInfo(cast).Symbol is null:
                    return ValueWritesMemory(cast.Expression, model);
                case BinaryExpressionSyntax binary when
                    model.GetOperation(binary) is IBinaryOperation { OperatorMethod: null }:
                    return ValueWritesMemory(binary.Left, model) || ValueWritesMemory(binary.Right, model);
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
        var place = branch is RefExpressionSyntax reference ? reference.Expression : branch;
        if (place is not ElementAccessExpressionSyntax element)
        {
            return ExpressionEffects.OfLocation(place, model);
        }

        // An array or a span that a variable holds is read as the variable alone, not its elements. One that is read from
        // memory (the field of an element) may be another one after the split
        var receiver = ExpressionEffects.Of(element.Expression, model);
        var reads = receiver.Reads;
        reads.AllLocals = false;
        if (model.GetSymbol(element.Expression.UnwrapParentheses()) is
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
