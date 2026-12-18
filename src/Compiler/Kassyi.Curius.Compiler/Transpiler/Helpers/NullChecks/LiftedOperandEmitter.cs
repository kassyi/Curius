using Kassyi.Curius.Compiler.Backends.Cpp;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>The temporary of an operand of a lifted operator.</summary>
/// <param name="Kind">How it is read.</param>
/// <param name="Number">Its number (<c>__curius_seq_&lt;n&gt;</c>), or -1 for a null constant.</param>
internal readonly record struct LiftedTemp(LiftedOperandKind Kind, int Number);

/// <summary>The operation of a lifted binary operator or compound assignment on the values of its operands.</summary>
/// <param name="Node">The expression, where a form that cannot be written is reported.</param>
/// <param name="Facts">The operator and the types of the values.</param>
/// <param name="Helper">The Prelude function that makes the operation, or null for a C++ operator.</param>
/// <param name="Site">The source location that a divisor check reports, when there is one.</param>
internal readonly record struct LiftedOperation(SyntaxNode Node, IntegerBinaryFacts Facts, string? Helper,
    NullCheckSite? Site);

/// <summary>
/// The parts that every lifted operator is written from: the temporaries of its operands, their <c>HasValue</c> and
/// <c>Value</c>, and the operation on the values (<see cref="LiftedOperatorEmitter"/>,
/// <see cref="LiftedUnaryEmitter"/>, <see cref="LiftedAssignmentEmitter"/>).
/// </summary>
internal static class LiftedOperandEmitter
{
    /// <summary>
    /// Evaluates an operand into a temporary. A null constant has none, and an operand of a <c>bool?</c> operator is a
    /// <c>bool?</c> whatever it was (<paramref name="logicType"/>).
    /// </summary>
    /// <remarks>
    /// <paramref name="original"/> is the expression the semantic model knows and <paramref name="lowered"/> the one
    /// that is written (<see cref="LoweredOperands"/>).
    /// </remarks>
    public static LiftedTemp DeclareOperand(in LiftedOperand operand, ITypeSymbol? logicType, SyntaxNode original,
        SyntaxNode lowered, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var kind = logicType != null ? LiftedOperandKind.Nullable : operand.Kind;
        if (operand.Kind == LiftedOperandKind.NullConstant && logicType == null)
        {
            return new LiftedTemp(LiftedOperandKind.NullConstant, -1);
        }

        var type = logicType ?? operand.Type;
        var number = EvaluationOrder.BeginTypedDeclaration(ref context, type);
        if (LoweredOperands.Counterpart(operand.Syntax, original, lowered) is { } syntax)
        {
            context.Visitor.Visit(syntax);
        }
        else
        {
            context.Emitter.Dialect.AppendType(ref context, type);
            writer.Append("()");
        }

        writer.AppendLine(";");
        return new LiftedTemp(kind, number);
    }

    /// <summary>
    /// Writes the operation on the values: a Prelude call, a masked shift, <c>fmod</c> or the C++ operator, cast back
    /// for an enum.
    /// </summary>
    public static void AppendOperation(in LiftedOperation operation, LiftedTemp left, LiftedTemp right,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var facts = operation.Facts;
        var kind = facts.Kind;
        if (operation.Helper is { } helper)
        {
            writer.Append(helper);
            using (writer.Parentheses())
            {
                AppendValue(left, ref context);
                writer.Append(',');
                AppendValue(right, ref context);
                NullCheckSiteWriter.AppendSiteArgument(writer, operation.Site);
            }

            return;
        }

        if (FloatingPointRemainder.GetHelper(kind, isBuiltIn: true, facts.Type) is { } remainder)
        {
            writer.Append(remainder);
            using (writer.Parentheses())
            {
                AppendValue(left, ref context);
                writer.Append(',');
                AppendValue(right, ref context);
            }

            return;
        }

        var mask = IntegerSemantics.GetShiftMask(in facts);
        if (kind == BinaryOperatorKind.UnsignedRightShift && mask == 0)
        {
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, operation.Node,
                operation.Node.Kind().ToString());
            context.Visitor.AppendUnsupportedPlaceholder(operation.Node);
            return;
        }

        var narrow = IntegerSemantics.TryGetNarrowEnumResultType(in facts, out var narrowType);
        if (narrow)
        {
            ArithmeticConversionsEmitter.AppendConversion(narrowType!, ref context);
        }

        using (narrow ? writer.Parentheses() : default)
        {
            AppendValue(left, ref context);
            writer.Append(OperatorText(kind));
            if (mask != 0)
            {
                using (writer.Parentheses())
                {
                    AppendValue(right, ref context);
                    writer.Append($"&{mask}");
                }
            }
            else
            {
                AppendValue(right, ref context);
            }
        }
    }

    /// <summary>
    /// Writes <c>x &amp; y</c> of <c>bool?</c> as <c>(x.Value || !(y.Value || x.HasValue)) ? y : x</c>, and <c>x |
    /// y</c> as the same test with the arms swapped (Roslyn <c>LowerLiftedBooleanOperator</c>): a null has the
    /// <c>Value</c> false.
    /// </summary>
    public static void AppendBooleanLogic(BinaryOperatorKind kind, int left, int right, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (writer.Parentheses())
        {
            EvaluationOrder.AppendTempName(writer, left);
            writer.Append(".Value || !");
            using (writer.Parentheses())
            {
                EvaluationOrder.AppendTempName(writer, right);
                writer.Append(".Value || ");
                EvaluationOrder.AppendTempName(writer, left);
                writer.Append(".HasValue");
            }
        }

        writer.Append(" ? ");
        EvaluationOrder.AppendTempName(writer, kind == BinaryOperatorKind.And ? right : left);
        writer.Append(" : ");
        EvaluationOrder.AppendTempName(writer, kind == BinaryOperatorKind.And ? left : right);
    }

    /// <summary>Writes the type of the result.</summary>
    public static void AppendResultType(ITypeSymbol type, ref TranspileContext context) =>
        context.Emitter.Dialect.AppendType(ref context, type);

    /// <summary>Writes <c>__curius_seq_&lt;n&gt;.HasValue</c>.</summary>
    public static void AppendHasValue(LiftedTemp operand, ref TranspileContext context)
    {
        EvaluationOrder.AppendTempName(context.Emitter.Writer, operand.Number);
        context.Emitter.Writer.Append(".HasValue");
    }

    /// <summary>
    /// Writes <c>__curius_seq_&lt;n&gt;.Value</c>, or <c>__curius_seq_&lt;n&gt;</c> for a value that was never wrapped.
    /// </summary>
    public static void AppendValue(LiftedTemp operand, ref TranspileContext context)
    {
        EvaluationOrder.AppendTempName(context.Emitter.Writer, operand.Number);
        if (operand.Kind == LiftedOperandKind.Nullable)
        {
            context.Emitter.Writer.Append(".Value");
        }
    }

    /// <summary>The C++ spelling of the operator.</summary>
    public static string OperatorText(BinaryOperatorKind kind) => kind switch
    {
        BinaryOperatorKind.Add => "+",
        BinaryOperatorKind.Subtract => "-",
        BinaryOperatorKind.Multiply => "*",
        BinaryOperatorKind.Divide => "/",
        BinaryOperatorKind.Remainder => "%",
        BinaryOperatorKind.LeftShift => "<<",
        BinaryOperatorKind.RightShift or BinaryOperatorKind.UnsignedRightShift => ">>",
        BinaryOperatorKind.And => "&",
        BinaryOperatorKind.Or => "|",
        BinaryOperatorKind.ExclusiveOr => "^",
        BinaryOperatorKind.Equals => "==",
        BinaryOperatorKind.NotEquals => "!=",
        BinaryOperatorKind.LessThan => "<",
        BinaryOperatorKind.LessThanOrEqual => "<=",
        BinaryOperatorKind.GreaterThan => ">",
        BinaryOperatorKind.GreaterThanOrEqual => ">=",
        _ => throw new InvalidOperationException($"The lifted operator {kind} has no C++ operator.")
    };
}
