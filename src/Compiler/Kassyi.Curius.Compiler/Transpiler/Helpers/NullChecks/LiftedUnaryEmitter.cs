using Microsoft.CodeAnalysis.Operations;
using static Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks.LiftedOperandEmitter;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Writes the lifted unary operators of a <c>Nullable&lt;T&gt;</c> operand (<c>-p</c>, <c>+p</c>, <c>~p</c>,
/// <c>!b</c>).
/// </summary>
internal static class LiftedUnaryEmitter
{
    /// <summary>
    /// Writes the lifted predefined unary operator <paramref name="operation"/> (<c>-p</c>, <c>+p</c>, <c>~p</c>,
    /// <c>!b</c> of a <c>Nullable</c> operand) of <paramref name="node"/>; returns whether it did.
    /// </summary>
    /// <remarks>
    /// <c>([&amp;]() { T? t = &lt;operand&gt;; return t.HasValue ? R(&lt;operation on t.Value&gt;) : R(); }())</c>
    /// (Roslyn <c>LocalRewriter_UnaryOperator</c>).
    /// </remarks>
    public static bool TryAppendUnary(ExpressionSyntax node, IOperation? operation, ref TranspileContext context)
    {
        if (operation is not IUnaryOperation { IsLifted: true, OperatorMethod: null, Type: { } resultType } unary ||
            LiftedOperators.ClassifyOperand(unary.Operand) is not
                { Kind: LiftedOperandKind.Nullable or LiftedOperandKind.NullConstant } operand)
        {
            return false;
        }

        var writer = context.Emitter.Writer;

        // !default(bool?), -(int?)null: a null constant has no value, so the result is null (and nothing to evaluate)
        if (operand.Kind == LiftedOperandKind.NullConstant)
        {
            AppendResultType(resultType, ref context);
            writer.Append("()");
            return true;
        }

        var valueType = resultType.UnwrapNullable();
        var facts = new IntegerUnaryFacts(unary.OperatorKind, valueType, IsBuiltIn: true, HasConstantValue: false,
            Operand: null);
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var temp = DeclareOperand(operand, logicType: null, unary.Syntax, node, ref context);
        sequence.Return();
        AppendHasValue(temp, ref context);
        writer.Append(" ? ");
        AppendResultType(resultType, ref context);
        using (writer.Parentheses())
        {
            AppendUnaryOperation(unary.OperatorKind, in facts, temp, ref context);
        }

        writer.Append(" : ");
        AppendResultType(resultType, ref context);
        writer.Append("()");
        return true;
    }

    // -t.Value (a Prelude call where it can wrap), +t.Value, ~t.Value (cast back for a narrow enum), !t.Value
    private static void AppendUnaryOperation(UnaryOperatorKind kind, in IntegerUnaryFacts facts, LiftedTemp operand,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (kind == UnaryOperatorKind.Minus && IntegerSemantics.GetNegationHelper(in facts) is { } helper)
        {
            writer.Append(helper);
            using (writer.Parentheses())
            {
                AppendValue(operand, ref context);
            }

            return;
        }

        var narrow = IntegerSemantics.TryGetNarrowEnumResultType(in facts, out var narrowType);
        if (narrow)
        {
            ArithmeticConversionsEmitter.AppendConversion(narrowType!, ref context);
        }

        using (narrow ? writer.Parentheses() : default)
        {
            writer.Append(kind switch
            {
                UnaryOperatorKind.Minus => "-",
                UnaryOperatorKind.Plus => "+",
                UnaryOperatorKind.BitwiseNegation => "~",
                _ => "!"
            });
            AppendValue(operand, ref context);
        }
    }
}
