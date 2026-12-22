using Microsoft.CodeAnalysis.Operations;
using static Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks.LiftedOperandEmitter;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Writes the lifted binary operators of <c>Nullable&lt;T&gt;</c> operands (<c>p + q</c>, <c>p &lt; 4</c>, <c>x &amp;
/// y</c> of <c>bool?</c>) as the test of <c>HasValue</c> and the operator on the values that C# lowers them to
/// (<see cref="LiftedOperators"/>; Roslyn <c>LocalRewriter_BinaryOperator</c>). C++ has no operator for
/// <c>System_Nullable</c>.
/// </summary>
/// <remarks>
/// Every operand is evaluated into a temporary of the type the operator takes it as, left first, in a lambda
/// (<see cref="EvaluationOrder"/>), so that the operands are evaluated once, in the C# order, and converted as C#
/// converts them. The operation on the values runs only when every operand has one, so a division checks its divisor
/// only then, as C# does.
/// </remarks>
internal static class LiftedOperatorEmitter
{
    /// <summary>
    /// Writes <paramref name="node"/> (the binary expression of <paramref name="operation"/>) when
    /// <paramref name="operation"/> is a lifted predefined operator; returns whether it did.
    /// </summary>
    public static bool TryAppendBinary(BinaryExpressionSyntax node, IBinaryOperation? operation,
        ref TranspileContext context)
    {
        if (operation == null || LiftedOperators.PlanBinary(operation) is not { } plan)
        {
            return false;
        }

        AppendBinary(node, operation.Syntax, in plan, ref context);
        return true;
    }

    // ([&]() { <T0> __curius_seq_0 = <left>; <T1> __curius_seq_1 = <right>; return <result>; }())
    private static void AppendBinary(BinaryExpressionSyntax node, SyntaxNode original, in LiftedBinaryPlan plan,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var valuesType = plan.Left.Kind == LiftedOperandKind.NullConstant ? plan.Right.Type : plan.Left.Type;
        var facts = new IntegerBinaryFacts(
            plan.Kind,
            plan.Form == LiftedBinaryForm.Comparison ? valuesType.UnwrapNullable() : plan.ResultValueType,
            plan.Left.Type.UnwrapNullable(),
            IsBuiltIn: true,
            HasConstantValue: false,
            Left: null,
            Right: null);
        var helper = plan.Form == LiftedBinaryForm.Arithmetic ? IntegerSemantics.GetBinaryHelper(in facts) : null;
        var operation = new LiftedOperation(node, facts, helper,
            DivisorCheckEmitter.PlanSites(helper, node, ref context).First);

        using var sequence = EvaluationOrder.BeginSequence(writer);
        var isLogic = plan.Form == LiftedBinaryForm.BooleanLogic;
        var left = DeclareOperand(plan.Left, isLogic ? plan.ResultType : null, original, node, ref context);
        var right = DeclareOperand(plan.Right, isLogic ? plan.ResultType : null, original, node, ref context);
        sequence.Return();
        switch (plan.Form)
        {
            case LiftedBinaryForm.Comparison:
                AppendComparison(plan.Kind, left, right, ref context);
                break;
            case LiftedBinaryForm.BooleanLogic:
                AppendBooleanLogic(plan.Kind, left.Number, right.Number, ref context);
                break;
            default:
                AppendArithmetic(in operation, plan.ResultType, left, right, ref context);
                break;
        }
    }

    // <has every value> ? R(<operation on the values>) : R(); a null constant makes the result null, and operands that
    // are never null give R(<operation on the values>)
    private static void AppendArithmetic(in LiftedOperation operation, ITypeSymbol resultType, LiftedTemp left,
        LiftedTemp right, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (left.Kind == LiftedOperandKind.NullConstant || right.Kind == LiftedOperandKind.NullConstant)
        {
            AppendResultType(resultType, ref context);
            writer.Append("()");
            return;
        }

        // Two operands that are never null ((int?)x + 1) leave nothing to test: the result always has a value
        var leftMayBeNull = left.Kind == LiftedOperandKind.Nullable;
        var rightMayBeNull = right.Kind == LiftedOperandKind.Nullable;
        if (leftMayBeNull)
        {
            AppendHasValue(left, ref context);
        }

        if (leftMayBeNull && rightMayBeNull)
        {
            writer.Append(" & ");
        }

        if (rightMayBeNull)
        {
            AppendHasValue(right, ref context);
        }

        writer.AppendIf(leftMayBeNull || rightMayBeNull, " ? ");
        AppendResultType(resultType, ref context);
        using (writer.Parentheses())
        {
            AppendOperation(in operation, left, right, ref context);
        }

        if (!leftMayBeNull && !rightMayBeNull)
        {
            return;
        }

        writer.Append(" : ");
        AppendResultType(resultType, ref context);
        writer.Append("()");
    }

    // ((lv == rv) && (lh == rh)) for ==, its negation for !=, (lv < rv && lh && rh) for the others: false whenever an
    // operand is null, except that two nulls are equal. The values of a null are the default, so an equal pair of
    // values with different HasValue is told apart by the HasValue test. This relies on the invariant of
    // System_Nullable that !HasValue implies Value is the default of T, whatever built the value (a constructor, a
    // lifted operator, a conversion from another Nullable): a null that held another value would compare equal to it
    internal static void AppendComparison(BinaryOperatorKind kind, LiftedTemp left, LiftedTemp right,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var isEquality = kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals;
        var isNegated = kind == BinaryOperatorKind.NotEquals;
        // Two null constants ((null, i) == (null, j) pairs the two literals): equal, and never ordered
        if (left.Kind == LiftedOperandKind.NullConstant && right.Kind == LiftedOperandKind.NullConstant)
        {
            writer.Append(isEquality && !isNegated ? "true" : "false");
            return;
        }

        if (left.Kind == LiftedOperandKind.NullConstant || right.Kind == LiftedOperandKind.NullConstant)
        {
            var other = left.Kind == LiftedOperandKind.NullConstant ? right : left;
            if (!isEquality || other.Kind == LiftedOperandKind.NonNull)
            {
                writer.Append(isNegated ? "true" : "false");
                return;
            }

            if (isNegated)
            {
                AppendHasValue(other, ref context);
            }
            else
            {
                writer.Append('!');
                AppendHasValue(other, ref context);
            }

            return;
        }

        if (isNegated)
        {
            writer.Append('!');
        }

        using (writer.Parentheses())
        {
            AppendValue(left, ref context);
            writer.Append(isEquality ? "==" : OperatorText(kind));
            AppendValue(right, ref context);
            if (isEquality && left.Kind == LiftedOperandKind.Nullable && right.Kind == LiftedOperandKind.Nullable)
            {
                writer.Append(" && ");
                AppendHasValue(left, ref context);
                writer.Append("==");
                AppendHasValue(right, ref context);
                return;
            }

            AppendHasValueTests(left, ref context);
            AppendHasValueTests(right, ref context);
        }
    }

    // && <temporary>.HasValue for an operand that may be null
    private static void AppendHasValueTests(LiftedTemp operand, ref TranspileContext context)
    {
        if (operand.Kind != LiftedOperandKind.Nullable)
        {
            return;
        }

        context.Emitter.Writer.Append(" && ");
        AppendHasValue(operand, ref context);
    }
}
