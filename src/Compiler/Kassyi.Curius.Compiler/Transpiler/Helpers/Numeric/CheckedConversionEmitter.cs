using Kassyi.Curius.Compiler.Analysis.Checks;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Numeric;

/// <summary>
/// Writes an explicit conversion of an integer, an enum or a floating-point value in a checked context as the tested
/// function (<c>__curius_narrow_checked</c>, <c>__curius_to_checked_i32</c>), so that every writer of a conversion
/// (a cast, an element of a tuple, the parts of a user-defined conversion) tests the value in the same way.
/// </summary>
internal static class CheckedConversionEmitter
{
    /// <summary>
    /// Writes <c>__curius_narrow_checked&lt;unsigned char,int&gt;((int)(x),&lt;site&gt;)</c> (or the function of a floating-point
    /// operand) for the conversion of the value that <paramref name="writeValue"/> writes, of the type
    /// <paramref name="sourceType"/>, to <paramref name="targetType"/>; returns false, and writes nothing, when the
    /// conversion cannot throw (its source range fits the target) or is not one of integers, enums and floating point.
    /// A <c>Nullable</c> operand reads its value, a <c>Nullable</c> target wraps the result, and a <c>Nullable</c>
    /// converted to a <c>Nullable</c> is the lambda that tests <c>HasValue</c> first.
    /// </summary>
    /// <param name="operandRange">The values of the operand when they are known, or null.</param>
    /// <param name="siteNode">The expression that the error site names.</param>
    public static bool TryAppend(ITypeSymbol? sourceType, ITypeSymbol? targetType, IntegerRange? operandRange,
        ExpressionSyntax siteNode, UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context)
    {
        if (sourceType == null || targetType == null)
        {
            return false;
        }

        var sourceNullable = IsNullable(sourceType);
        var targetNullable = IsNullable(targetType);
        if (CheckedIntegerSemantics.GetConversion(
                UnwrapNullable(sourceType),
                UnwrapNullable(targetType),
                sourceNullable ? null : operandRange
            ) is not { } conversion)
        {
            return false;
        }

        var site = DivisorCheckEmitter.PlanOverflowSite(siteNode, ref context);
        var writer = context.Emitter.Writer;
        if (sourceNullable && targetNullable)
        {
            const string temp = CuriusInternalNames.Lowering.CoalesceTemp;
            using (writer.ImmediatelyInvokedLambda())
            {
                writer.Append($"auto {temp} = ");
                writeValue(ref context);
                writer.AppendLine(";");
                writer.Append($"return {temp}.HasValue ? ");
                context.Emitter.Dialect.AppendType(ref context, targetType);
                using (writer.Parentheses())
                {
                    IntegerSemanticsEmitter.AppendCheckedPrefix(conversion, ref context);
                    writer.Append($"{temp}.Value");
                    IntegerSemanticsEmitter.AppendCheckedSuffix(conversion, site, ref context);
                }

                writer.Append(" : ");
                context.Emitter.Dialect.AppendType(ref context, targetType);
                writer.AppendLine("();");
            }

            return true;
        }

        if (targetNullable)
        {
            context.Emitter.Dialect.AppendType(ref context, targetType);
            writer.Append('(');
        }

        IntegerSemanticsEmitter.AppendCheckedPrefix(conversion, ref context);
        if (sourceNullable)
        {
            using (writer.Parentheses())
            {
                writeValue(ref context);
            }

            writer.Append(".Value");
        }
        else
        {
            writeValue(ref context);
        }

        IntegerSemanticsEmitter.AppendCheckedSuffix(conversion, site, ref context);
        if (targetNullable)
        {
            writer.Append(')');
        }

        return true;
    }

    private static ITypeSymbol UnwrapNullable(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var s] }
            ? s
            : type;

    private static bool IsNullable(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
}
