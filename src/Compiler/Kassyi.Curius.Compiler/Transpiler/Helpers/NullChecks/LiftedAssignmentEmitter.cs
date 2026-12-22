using Microsoft.CodeAnalysis.Operations;
using static Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks.LiftedOperandEmitter;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Writes the lifted operators that store into a <c>Nullable&lt;T&gt;</c>: the increment and decrement (<c>p++</c>) and
/// the compound assignment (<c>p += q</c>).
/// </summary>
internal static class LiftedAssignmentEmitter
{
    /// <summary>
    /// Writes the lifted increment or decrement <paramref name="step"/> of <paramref name="node"/> on the
    /// <c>Nullable</c> <paramref name="operand"/>; returns whether it did.
    /// </summary>
    /// <remarks>
    /// <c>([&amp;]() { auto&amp;&amp; l = &lt;operand&gt;; auto old = l; l = old.HasValue ? R(&lt;step of
    /// old.Value&gt;) : R(); return l; }())</c>: the location is found once, the old value is read before the store,
    /// and the store is made whether or not there is a value, as in Roslyn (<c>LocalRewriter_UnaryOperator</c>).
    /// </remarks>
    public static bool TryAppendStep(ExpressionSyntax node, ExpressionSyntax operand,
        IIncrementOrDecrementOperation step, ref TranspileContext context)
    {
        if (!step.IsLifted || step.OperatorMethod != null || step.Target.Type is not { } targetType)
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        var valueType = targetType.UnwrapNullable();
        var facts = new IntegerStepFacts(step.Kind == OperationKind.Increment, valueType, valueType, IsBuiltIn: true);
        var helper = IntegerSemantics.GetStepHelper(in facts, undo: false);
        var narrowing = IntegerSemantics.GetStepNarrowing(in facts);
        var isValueUsed = IntegerSemanticsEmitter.IsValueUsed(node, context.Query.SemanticModel);
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var location = EvaluationOrder.DeclareLocation(ref context, operand);
        var old = EvaluationOrder.DeclareCopy(ref context, in location);
        EvaluationOrder.AppendLocation(ref context, in location);
        writer.Append(" = ");
        EvaluationOrder.AppendTempName(writer, old);
        writer.Append(".HasValue ? ");
        AppendResultType(targetType, ref context);
        using (writer.Parentheses())
        {
            if (narrowing != null)
            {
                ArithmeticConversionsEmitter.AppendConversion(narrowing, ref context);
            }

            AppendStepOperation(step.Kind == OperationKind.Increment, helper, old, ref context);
        }

        writer.Append(" : ");
        AppendResultType(targetType, ref context);
        writer.AppendLine("();");
        if (isValueUsed)
        {
            sequence.Return();
            if (step.IsPostfix)
            {
                EvaluationOrder.AppendTempName(writer, old);
            }
            else
            {
                EvaluationOrder.AppendLocation(ref context, in location);
            }
        }

        return true;
    }

    // __curius_add_i32(old.Value,1), or (old.Value+1)
    private static void AppendStepOperation(bool isIncrement, string? helper, int old, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (helper != null)
        {
            writer.Append(helper);
        }

        using (writer.Parentheses())
        {
            EvaluationOrder.AppendTempName(writer, old);
            writer.Append(".Value");
            writer.Append(helper != null ? "," : isIncrement ? "+" : "-");
            writer.Append('1');
        }
    }

    /// <summary>
    /// Writes the lifted compound assignment <paramref name="operation"/> (<c>p += q</c> of a <c>Nullable</c> target)
    /// of <paramref name="node"/>; returns whether it did.
    /// </summary>
    /// <remarks>
    /// <c>([&amp;]() { auto&amp;&amp; l = &lt;target&gt;; auto old = l; &lt;T&gt; r = &lt;value&gt;;
    /// l = (old.HasValue &amp; r.HasValue) ? R((T)&lt;operation on the values&gt;) : R(); return l; }())</c>: the
    /// target is found and read first, as C# does, and written whether or not there is a value.
    /// </remarks>
    public static bool TryAppendCompound(AssignmentExpressionSyntax node, ICompoundAssignmentOperation operation,
        ref TranspileContext context)
    {
        if (PlanCompound(node, operation, ref context) is not { } plan)
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        var isValueUsed = IntegerSemanticsEmitter.IsValueUsed(node, context.Query.SemanticModel);
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var location = EvaluationOrder.DeclareLocation(ref context, node.Left);
        var old = new LiftedTemp(LiftedOperandKind.Nullable, EvaluationOrder.DeclareCopy(ref context, in location));
        var right = DeclareOperand(plan.Value, plan.IsLogic ? plan.TargetType : null, operation.Syntax, node,
            ref context);
        EvaluationOrder.AppendLocation(ref context, in location);
        writer.Append(" = ");
        AppendCompoundValue(in plan, old, right, ref context);
        writer.AppendLine(";");
        if (isValueUsed)
        {
            sequence.Return();
            EvaluationOrder.AppendLocation(ref context, in location);
        }

        return true;
    }

    // How a lifted compound assignment is written. Narrowing is the type of the target's value that the result of the
    // operation is cast back to (short? += int), or null
    private readonly record struct CompoundPlan(LiftedOperation Operation, LiftedOperand Value, ITypeSymbol TargetType,
        ITypeSymbol? Narrowing, bool IsLogic);

    // The choice of the operator's type and of its helper; null for an operation that is not a lifted predefined one
    private static CompoundPlan? PlanCompound(AssignmentExpressionSyntax node, ICompoundAssignmentOperation operation,
        ref TranspileContext context)
    {
        if (!operation.IsLifted || operation.OperatorMethod != null ||
            operation.Target.Type is not { } targetType || operation.Value.Type is not { } valueType ||
            LiftedOperators.ClassifyOperand(operation.Value) is not { } value)
        {
            return null;
        }

        var kind = operation.OperatorKind;
        var targetValueType = targetType.UnwrapNullable();
        var isLogic = kind is BinaryOperatorKind.And or BinaryOperatorKind.Or &&
                      targetValueType.SpecialType == SpecialType.System_Boolean;
        var special = IntegerSemantics.GetCompoundOperatorType(kind, targetValueType, valueType.UnwrapNullable());
        var operatorType = special == SpecialType.None
            ? targetValueType
            : context.Query.SemanticModel.Compilation.GetSpecialType(special);
        var facts = new IntegerBinaryFacts(kind, operatorType, operatorType, IsBuiltIn: true,
            HasConstantValue: false, Left: null, Right: null);
        var helper = isLogic ? null : IntegerSemantics.GetBinaryHelper(in facts);
        // A lifted operation in a checked context is reported before (CheckedArithmeticInterceptor): the helper tests a
        // divisor only
        var site = DivisorCheckEmitter.PlanSites(helper, node, ref context).First;
        var narrowing = operatorType.SpecialType == targetValueType.SpecialType ? null : targetValueType;
        return new CompoundPlan(new LiftedOperation(node, facts, helper, site), value, targetType, narrowing, isLogic);
    }

    // <old and right have a value> ? R((T)<operation on the values>) : R(), or the three-valued logic of bool?
    private static void AppendCompoundValue(in CompoundPlan plan, LiftedTemp old, LiftedTemp right,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (plan.IsLogic)
        {
            AppendBooleanLogic(plan.Operation.Facts.Kind, old.Number, right.Number, ref context);
            return;
        }

        if (right.Kind == LiftedOperandKind.NullConstant)
        {
            AppendResultType(plan.TargetType, ref context);
            writer.Append("()");
            return;
        }

        AppendHasValue(old, ref context);
        if (right.Kind == LiftedOperandKind.Nullable)
        {
            writer.Append(" & ");
            AppendHasValue(right, ref context);
        }

        writer.Append(" ? ");
        AppendResultType(plan.TargetType, ref context);
        using (writer.Parentheses())
        {
            if (plan.Narrowing != null)
            {
                ArithmeticConversionsEmitter.AppendConversion(plan.Narrowing, ref context);
            }

            using (plan.Narrowing != null ? writer.Parentheses() : default)
            {
                AppendOperation(plan.Operation, old, right, ref context);
            }
        }

        writer.Append(" : ");
        AppendResultType(plan.TargetType, ref context);
        writer.Append("()");
    }
}
