using Kassyi.Curius.Compiler.Analysis.Checks;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles explicit C# type cast expressions into C-style parenthesized casts in target dialect code.
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class CastExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<CastExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="CastExpressionTranspilerRule"/>.
    /// </summary>
    public CastExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(CastExpressionSyntax node, ref TranspileContext context)
    {
        // An integer constant is written as its value, as the binary operators write theirs: (int)(3L << 65) is 6 (#722)
        var model = context.Query.SemanticModel;
        var operation = model.GetSafeOperation(node) is { } bound &&
                        bound.Syntax.RawKind == node.RawKind
            ? bound
            : null;
        if (IntegerSemanticsEmitter.TryAppendConstant(operation, node, ref context))
        {
            return;
        }

        var delegateForm = DelegateCasts.Plan(node, model, context.Emitter.Dialect);
        var targetType = model.GetTypeSymbol(node.Type);
        var conversionMethod = operation is IConversionOperation
        {
            Conversion: { IsUserDefined: true, MethodSymbol: { } opMethod }
        }
            ? opMethod
            : model.GetSymbol(node) as IMethodSymbol;
        // A ref struct conversion of another assembly is a C++ member of the struct that its record defines
        _ = ImportedStructMembers.TryFailUnusableConversion(conversionMethod, node, viaMacroArgument: false,
            ref context);
        if (StructConversionEmitter.IsEmittedStructConversion(conversionMethod, model.Compilation) &&
            conversionMethod != null)
        {
            // The standard conversions around the operator are explicit: a checked context tests them
            UserDefinedConversionHelper.AppendConversionCall(conversionMethod, node.Expression, targetType, ref context,
                OverflowContext.IsChecked(model, node) ? node : null);
            return;
        }

        // A float or double converted to an integer saturates and NaN gives 0, as .NET converts it; C++ leaves an
        // out-of-range conversion undefined (#724). A type narrower than int is the int result truncated:
        // (unsigned char)__curius_to_i32(x). A cast synthesized by foreach lowering (#995) has no bound conversion
        // operation and resolves its source and target types from the expressions.
        var sourceType = operation is IConversionOperation convOp
            ? convOp.Operand.Type
            : GetSynthesizedSourceType(node, model);
        var sourceUnderlying = sourceType is INamedTypeSymbol
        {
            OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var s]
        }
            ? s
            : sourceType;
        var targetUnderlying = targetType is INamedTypeSymbol
        {
            OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var t]
        }
            ? t
            : targetType;
        var isLiftedNumeric = (sourceType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } ||
                               targetType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T }) &&
                              sourceUnderlying != null && targetUnderlying != null;

        // A conversion in a checked context throws OverflowException for a value that does not fit (#2265)
        // (the cast that the lowering of a foreach writes has no bound operation: its context is that of the loop)
        if (operation is null or IConversionOperation &&
            TryAppendCheckedConversion(node, operation as IConversionOperation, sourceType, targetType, ref context))
        {
            return;
        }

        var helper = isLiftedNumeric
            ? IntegerSemantics.GetConversionHelper(sourceUnderlying, targetUnderlying, out var needsCast)
            : (operation is IConversionOperation conversion
                ? IntegerSemantics.GetConversionHelper(conversion, out needsCast)
                : IntegerSemantics.GetConversionHelper(sourceType, targetType, out needsCast));
        if (helper != null)
        {
            if (isLiftedNumeric)
            {
                if (sourceType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } &&
                    targetType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
                {
                    const string temp = CuriusInternalNames.Lowering.CoalesceTemp;
                    using (context.Emitter.Writer.ImmediatelyInvokedLambda())
                    {
                        context.Emitter.Writer.Append($"auto {temp} = ");
                        context.Visitor.Visit(node.Expression);
                        context.Emitter.Writer.AppendLine(";");

                        context.Emitter.Writer.Append($"return {temp}.HasValue ? ");
                        context.Emitter.Dialect.AppendType(ref context, targetType);
                        using (context.Emitter.Writer.Parentheses())
                        {
                            if (needsCast && targetUnderlying != null)
                            {
                                using (context.Emitter.Writer.Parentheses())
                                {
                                    context.Emitter.Dialect.AppendType(ref context, targetUnderlying);
                                }
                            }

                            context.Emitter.Writer.Append($"{helper}({temp}.Value)");
                        }

                        context.Emitter.Writer.Append(" : ");
                        context.Emitter.Dialect.AppendType(ref context, targetType);
                        context.Emitter.Writer.AppendLine("();");
                    }

                    return;
                }

                if (targetType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                    using (context.Emitter.Writer.Parentheses())
                    {
                        if (needsCast && targetUnderlying != null)
                        {
                            using (context.Emitter.Writer.Parentheses())
                            {
                                context.Emitter.Dialect.AppendType(ref context, targetUnderlying);
                            }
                        }

                        context.Emitter.Writer.Append($"{helper}(");
                        context.Visitor.Visit(node.Expression);
                        context.Emitter.Writer.Append(")");
                    }

                    return;
                }

                if (needsCast && targetType != null)
                {
                    using (context.Emitter.Writer.Parentheses())
                    {
                        context.Emitter.Dialect.AppendType(ref context, targetType);
                    }
                }

                context.Emitter.Writer.Append(helper);
                using (context.Emitter.Writer.Parentheses())
                {
                    AppendValueOf(node.Expression, ref context);
                }

                return;
            }

            if (needsCast)
            {
                using (context.Emitter.Writer.Parentheses())
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                }
            }

            IntegerSemanticsEmitter.AppendUnaryCall(helper, node.Expression, site: null, ref context);
            return;
        }

        if (TryAppendTupleCast(node, sourceType, targetType, ref context) ||
            TryAppendNullableValueCast(node, sourceType, sourceUnderlying, targetType, ref context) ||
            TryAppendNullArrayCast(node, targetType, model, ref context))
        {
            return;
        }

        if (delegateForm == DelegateCastForm.OmitCast &&
            targetType is not null &&
            node.Expression.UnwrapParentheses() is LiteralExpressionSyntax nullLiteral &&
            LiteralTranspiler.TryAppendDelegateNull(nullLiteral, targetType, ref context))
        {
            return;
        }

        if (delegateForm != DelegateCastForm.OmitCast)
        {
            using (context.Emitter.Writer.Parentheses())
            {
                context.Emitter.Dialect.AppendType(ref context, targetType);
            }
        }

        context.Visitor.Visit(node.Expression);
    }

    // A tuple, or a Nullable of one, cast to a tuple of other element types is converted element by element: C++ has no
    // conversion between two System_ValueTuple specializations. The elements of a literal are converted where the
    // literal is written
    private static bool TryAppendTupleCast(CastExpressionSyntax node, ITypeSymbol? sourceType, ITypeSymbol? targetType,
        ref TranspileContext context)
    {
        if (sourceType is null || targetType is null ||
            node.Expression.UnwrapParentheses() is TupleExpressionSyntax ||
            !TupleElementConversion.ConvertsElements(sourceType, targetType))
        {
            return false;
        }

        // The elements are converted explicitly: in a checked context each one that may not fit is tested
        TupleConversions.Append(sourceType, targetType,
            (ref TranspileContext ctx) => ctx.Visitor.Visit(node.Expression), ref context,
            OverflowContext.IsChecked(context.Query.SemanticModel, node) ? node : null);
        return true;
    }

    // checked((byte)x): __curius_narrow_checked<unsigned char,int>((int)(x),<site>), checked((int)f):
    // __curius_to_checked_i32(f,<site>) (CheckedConversionEmitter)
    private static bool TryAppendCheckedConversion(CastExpressionSyntax node, IConversionOperation? operation,
        ITypeSymbol? sourceType, ITypeSymbol? targetType, ref TranspileContext context)
    {
        var isChecked = operation != null
            ? operation.OperatorMethod == null && IntegerOperationFacts.IsChecked(operation)
            : sourceType != null && OverflowContext.IsChecked(context.Query.SemanticModel, node);
        return isChecked &&
               CheckedConversionEmitter.TryAppend(
                   sourceType,
                   targetType,
                   operation == null ? null : OperationRanges.Of(operation.Operand),
                   node,
                   (ref TranspileContext ctx) => ctx.Visitor.Visit(node.Expression),
                   ref context);
    }

    // A Nullable<S> converted to S or to another type reads its Value, then converts it as S converts (#1143):
    // (int)opt is (opt).Value, (long)opt is (long long)(opt).Value
    private static bool TryAppendNullableValueCast(CastExpressionSyntax node, ITypeSymbol? sourceType,
        ITypeSymbol? sourceUnderlying, ITypeSymbol? targetType, ref TranspileContext context)
    {
        if (!IsNullable(sourceType) || targetType == null || IsNullable(targetType))
        {
            return false;
        }

        if (!targetType.IsEqualTo(sourceUnderlying))
        {
            using (context.Emitter.Writer.Parentheses())
            {
                context.Emitter.Dialect.AppendType(ref context, targetType);
            }
        }

        AppendValueOf(node.Expression, ref context);
        return true;
    }

    // (int[])null, (int[])null! and (int[]?)default: the null array, the empty view of the target type (data is
    // nullptr); the view has no constructor from nullptr and no cast from {}, so (CuriusArray<int>)nullptr would not
    // compile
    private static bool TryAppendNullArrayCast(CastExpressionSyntax node, ITypeSymbol? targetType, SemanticModel model,
        ref TranspileContext context)
    {
        if (targetType is not { } arrayType || !arrayType.IsArrayLikeType() ||
            !IsNullArrayValue(NullRepresentation.SkipNullPreservingConversions(node.Expression, model), model))
        {
            return false;
        }

        LiteralTranspiler.AppendEmptyView(arrayType, ref context);
        return true;
    }

    // null, default, or default(T) of an array-like T
    private static bool IsNullArrayValue(ExpressionSyntax operand, SemanticModel model) =>
        operand.IsKind(SyntaxKind.NullLiteralExpression, SyntaxKind.DefaultLiteralExpression) ||
        (operand is DefaultExpressionSyntax && model.GetTypeSymbol(operand).IsArrayLikeType());

    private static bool IsNullable(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    // <nullable>.Value, with the nullable in parentheses unless it is a primary expression (a name, a member or element
    // access, a call), which binds before the member access as it is
    private static void AppendValueOf(ExpressionSyntax nullable, ref TranspileContext context)
    {
        using (nullable is IdentifierNameSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or
                   InvocationExpressionSyntax or ParenthesizedExpressionSyntax
                   ? default
                   : context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(nullable);
        }

        context.Emitter.Writer.Append(".Value");
    }

    private static ITypeSymbol? GetSynthesizedSourceType(CastExpressionSyntax node, SemanticModel model)
    {
        return model.GetTypeSymbol(node.Expression.UnwrapParentheses()) ??
               // [WHY] The type of the expression as written: the collection of the loop operation is converted to
               // IEnumerable when it is an array
               (model.GetSafeOperation(node) is IForEachLoopOperation { Syntax: ForEachStatementSyntax loop } &&
                model.Compilation.GetSemanticModel(loop.SyntaxTree).GetTypeSymbol(loop.Expression)
                    .TryGetArrayLikeElementType(out var elementType)
                   ? elementType
                   : null);
    }
}
