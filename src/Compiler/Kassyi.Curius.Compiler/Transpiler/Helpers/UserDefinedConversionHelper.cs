namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Emits calls to user-defined struct conversion operators (<c>implicit operator</c> and <c>explicit operator</c>),
/// which <see cref="StructConversionEmitter"/> emits as free device functions
/// (<c>__curius_fn_&lt;Type&gt;__op_Implicit</c> / <c>__op_Explicit</c>).
/// </summary>
internal static class UserDefinedConversionHelper
{
    /// <summary>
    /// When <paramref name="expression"/> has an implicit user-defined struct conversion in its context, emits the
    /// conversion function call around <paramref name="expression"/> and returns <see langword="true"/>.
    /// </summary>
    public static bool TryAppendImplicitConversion(ExpressionSyntax expression, ref TranspileContext context)
    {
        if (FindImplicitConversion(expression, ref context) is not { } conversionMethod)
        {
            return false;
        }

        // A ref struct conversion of another assembly is a C++ member of the struct that its record defines
        var model = context.Query.SemanticModel;
        if (ImportedStructMembers.TryFailUnusableConversion(conversionMethod, expression, viaMacroArgument: false,
                ref context) ||
            !StructConversionEmitter.IsEmittedStructConversion(conversionMethod, model.Compilation))
        {
            return false;
        }

        var previousSuppressed = context.Emitter.SuppressImplicitConversionNode;
        context.Emitter.SuppressImplicitConversionNode = expression;
        try
        {
            AppendConversionCall(
                conversionMethod,
                expression,
                model.GetConvertedTypeSymbol(expression),
                ref context);
            return true;
        }
        finally
        {
            context.Emitter.SuppressImplicitConversionNode = previousSuppressed;
        }
    }

    /// <summary>
    /// Whether <see cref="TryAppendImplicitConversion"/> would write <paramref name="expression"/> as a call of a
    /// user-defined implicit conversion. It writes nothing.
    /// </summary>
    public static bool HasImplicitConversion(ExpressionSyntax expression, ref TranspileContext context) =>
        FindImplicitConversion(expression, ref context) is { } conversion &&
        StructConversionEmitter.IsEmittedStructConversion(conversion, context.Query.SemanticModel.Compilation);

    // The implicit user-defined conversion operator of <expression> after struct substitution, or null when there is
    // none to write; whether the operator can be written is decided by the callers
    private static IMethodSymbol? FindImplicitConversion(ExpressionSyntax expression, ref TranspileContext context)
    {
        if (expression is ParenthesizedExpressionSyntax ||
            context.Emitter.SuppressImplicitConversionNode == expression ||
            !StructConversionEmitter.HasEmittedStructConversions(context.Query.SemanticModel.Compilation))
        {
            return null;
        }

        var model = context.Query.SemanticModel;
        if (model.GetSafeConversion(expression) is not
            {
                IsImplicit: true,
                IsUserDefined: true,
                MethodSymbol: { } conversionMethod
            })
        {
            return null;
        }

        // For a CastExpressionSyntax, GetConversion returns the cast's own conversion unless an outer implicit
        // conversion sits above the cast; CastExpressionTranspilerRule handles the cast's own conversion.
        if (expression is CastExpressionSyntax cast &&
            model.GetSymbol(cast) is IMethodSymbol castMethod &&
            conversionMethod.IsEqualTo(castMethod))
        {
            return null;
        }

        return SubstituteStructConversion(conversionMethod, ref context);
    }

    /// <summary>
    /// Emits a call to <paramref name="conversion"/> on <paramref name="operand"/>, wrapping with a post-conversion to
    /// <paramref name="targetType"/> when the surrounding conversion includes a standard conversion after the
    /// user-defined operator.
    /// </summary>
    public static void AppendConversionCall(
        IMethodSymbol conversion,
        ExpressionSyntax operand,
        ITypeSymbol? targetType,
        ref TranspileContext context,
        ExpressionSyntax? checkedAt = null) =>
        AppendConversionCall(
            conversion,
            context.Query.SemanticModel.GetTypeSymbol(operand),
            (ref TranspileContext ctx) => ctx.Visitor.Visit(operand),
            targetType,
            ref context,
            checkedAt ?? operand,
            checkedAt);

    /// <summary>Writes the operand of a conversion call, which has no expression of its own to visit.</summary>
    public delegate void WriteOperand(ref TranspileContext context);

    /// <summary>
    /// Emits a call to <paramref name="conversion"/> on the value that <paramref name="writeOperand"/> writes (a tuple
    /// element read from a temporary has no expression to visit), which has the type <paramref name="operandType"/>.
    /// </summary>
    /// <param name="site">
    /// Where the failure of a <c>Nullable</c> without a value is reported, when the conversion reads its value.
    /// </param>
    /// <param name="checkedAt">
    /// The expression of an explicit conversion in a checked context, or null. The standard conversions around the
    /// operator (the operand to its parameter, its result to the target) are explicit then, and each one that may not
    /// fit is tested (<see cref="CheckedConversionEmitter"/>); one that involves a <c>Nullable</c> is reported as
    /// CURI0003 instead.
    /// </param>
    public static void AppendConversionCall(
        IMethodSymbol conversion,
        ITypeSymbol? operandType,
        WriteOperand writeOperand,
        ITypeSymbol? targetType,
        ref TranspileContext context,
        SyntaxNode site,
        ExpressionSyntax? checkedAt = null)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        conversion = SubstituteStructConversion(conversion, ref context);
        if (checkedAt != null && TryAppendCheckedParts(conversion, operandType, writeOperand, targetType, checkedAt,
                ref context))
        {
            return;
        }

        StructOrdering.RegisterUsedStructIfApplicable(conversion.ContainingType, ref context);
        var returnType = StructTypeSubstitution.SubstituteTypeParameters(
            conversion.ReturnType,
            context.Emitter.CurrentStructType,
            compilation);
        StructOrdering.RegisterUsedStructIfApplicable(returnType, ref context);

        ITypeSymbol? paramType = null;
        var isByRefParam = false;
        if (conversion.Parameters.Length > 0)
        {
            paramType = StructTypeSubstitution.SubstituteTypeParameters(
                conversion.Parameters[0].Type,
                context.Emitter.CurrentStructType,
                compilation);
            StructOrdering.RegisterUsedStructIfApplicable(paramType, ref context);
            isByRefParam = conversion.Parameters[0].RefKind is RefKind.In or RefKind.RefReadOnlyParameter;
        }

        targetType = StructTypeSubstitution.SubstituteTypeParameters(
            targetType,
            context.Emitter.CurrentStructType,
            compilation);

        var isLifted = operandType is INamedTypeSymbol
                       {
                           OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1
                       } nullableOperand &&
                       paramType != null &&
                       !nullableOperand.IsEqualTo(paramType) &&
                       nullableOperand.TypeArguments[0].IsEqualTo(paramType);

        if (isLifted && targetType is not null and not IErrorTypeSymbol && !IsNullable(targetType))
        {
            // (T)n of a Nullable<S> without a value throws in C#: only a conversion to a Nullable is lifted
            var writeNullable = writeOperand;
            writeOperand = (ref TranspileContext ctx) => NullableValueEmitter.Append(site, writeNullable, ref ctx);
        }
        else if (isLifted)
        {
            const string temp = CuriusInternalNames.Lowering.CoalesceTemp;
            using (context.Emitter.Writer.ImmediatelyInvokedLambda())
            {
                context.Emitter.Writer.Append($"auto {temp} = ");
                writeOperand(ref context);
                context.Emitter.Writer.AppendLine(";");

                context.Emitter.Writer.Append($"return {temp}.HasValue ? ");
                if (targetType != null)
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                }

                using (context.Emitter.Writer.Parentheses())
                {
                    context.Emitter.Writer.Append(GlobalCppNames.GetFunctionName(conversion));
                    using (context.Emitter.Writer.Parentheses())
                    {
                        if (isByRefParam && paramType != null)
                        {
                            context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempAddress);
                            using (context.Emitter.Writer.InlineScope("<", ">"))
                            {
                                context.Emitter.Dialect.AppendType(ref context, paramType);
                            }

                            using (context.Emitter.Writer.Parentheses())
                            {
                                context.Emitter.Writer.Append($"{temp}.Value");
                            }
                        }
                        else
                        {
                            context.Emitter.Writer.Append($"{temp}.Value");
                        }
                    }
                }

                context.Emitter.Writer.Append(" : ");
                if (targetType != null)
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                }

                context.Emitter.Writer.AppendLine("();");
            }

            return;
        }

        var needsOuterCast = targetType is not null and not IErrorTypeSymbol &&
                             returnType != null &&
                             !targetType.IsEqualTo(returnType);
        if (needsOuterCast && targetType != null)
        {
            if (targetType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
            {
                context.Emitter.Dialect.AppendType(ref context, targetType);
            }
            else
            {
                context.Emitter.Writer.Append("static_cast");
                using (context.Emitter.Writer.InlineScope("<", ">"))
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                }
            }

            using (context.Emitter.Writer.Parentheses())
            {
                AppendDirectCall(conversion, writeOperand, paramType, isByRefParam, ref context);
            }

            return;
        }

        AppendDirectCall(conversion, writeOperand, paramType, isByRefParam, ref context);
    }

    // The standard conversions of an explicit user-defined conversion in a checked context: the operand converted to the
    // parameter of the operator, and its result to the target. Each one that may not fit is the tested function; the
    // call itself is written as for an unchecked context, with the converted operand and the type of the result
    private static bool TryAppendCheckedParts(IMethodSymbol conversion, ITypeSymbol? operandType,
        WriteOperand writeOperand, ITypeSymbol? targetType, ExpressionSyntax checkedAt, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        var parameterType = conversion.Parameters.Length > 0
            ? StructTypeSubstitution.SubstituteTypeParameters(conversion.Parameters[0].Type,
                context.Emitter.CurrentStructType, compilation)
            : null;
        var returnType = StructTypeSubstitution.SubstituteTypeParameters(conversion.ReturnType,
            context.Emitter.CurrentStructType, compilation);
        targetType = StructTypeSubstitution.SubstituteTypeParameters(targetType, context.Emitter.CurrentStructType,
            compilation);
        var before = MayNotFit(operandType, parameterType);
        var after = MayNotFit(returnType, targetType);
        if (!before && !after)
        {
            return false;
        }

        if (IsNullable(operandType) || IsNullable(parameterType) || IsNullable(returnType) || IsNullable(targetType))
        {
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, checkedAt,
                GpuCodeConstraints.CheckedNullableUserConversion);
            context.Visitor.AppendUnsupportedPlaceholder(checkedAt);
            return true;
        }

        var operand = before
            ? (WriteOperand)((ref TranspileContext ctx) =>
                CheckedConversionEmitter.TryAppend(operandType, parameterType, null, checkedAt, writeOperand, ref ctx))
            : writeOperand;
        // The operand that the call receives has the parameter type once it is converted
        var callOperandType = before ? parameterType : operandType;
        if (!after)
        {
            AppendConversionCall(conversion, callOperandType, operand, targetType, ref context, checkedAt);
            return true;
        }

        CheckedConversionEmitter.TryAppend(returnType, targetType, null, checkedAt,
            (ref TranspileContext ctx) => AppendConversionCall(
                conversion, callOperandType, operand, returnType, ref ctx, checkedAt),
            ref context);
        return true;
    }

    private static bool MayNotFit(ITypeSymbol? from, ITypeSymbol? to) =>
        from != null && to != null && !from.IsEqualTo(to) &&
        CheckedIntegerSemantics.GetConversion(from.UnwrapNullable(), to.UnwrapNullable(), null) != null;

    private static bool IsNullable(ITypeSymbol? type) =>
        type?.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    /// <summary>
    /// Emits a call to <paramref name="conversion"/> on the C++ local <paramref name="operand"/> (a loop variable that
    /// has no syntax node of its own): <c>__curius_fn_&lt;Type&gt;__op_Implicit(operand)</c>, with the operand passed
    /// by address when the operator takes it as <c>in</c>.
    /// </summary>
    public static void AppendConversionCall(IMethodSymbol conversion, string operand, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        conversion = SubstituteStructConversion(conversion, ref context);
        StructOrdering.RegisterUsedStructIfApplicable(conversion.ContainingType, ref context);
        StructOrdering.RegisterUsedStructIfApplicable(
            StructTypeSubstitution.SubstituteTypeParameters(
                conversion.ReturnType, context.Emitter.CurrentStructType, compilation),
            ref context);

        context.Emitter.Writer.Append(GlobalCppNames.GetFunctionName(conversion));
        using (context.Emitter.Writer.Parentheses())
        {
            if (conversion.Parameters is [{ RefKind: RefKind.In or RefKind.RefReadOnlyParameter } parameter])
            {
                var paramType = StructTypeSubstitution.SubstituteTypeParameters(
                    parameter.Type, context.Emitter.CurrentStructType, compilation);
                StructOrdering.RegisterUsedStructIfApplicable(paramType, ref context);
                context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempAddress);
                using (context.Emitter.Writer.InlineScope("<", ">"))
                {
                    context.Emitter.Dialect.AppendType(ref context, paramType);
                }

                using (context.Emitter.Writer.Parentheses())
                {
                    context.Emitter.Writer.Append(operand);
                }
            }
            else
            {
                context.Emitter.Writer.Append(operand);
            }
        }
    }

    private static void AppendDirectCall(
        IMethodSymbol conversion,
        WriteOperand writeOperand,
        ITypeSymbol? paramType,
        bool isByRefParam,
        ref TranspileContext context)
    {
        context.Emitter.Writer.Append(GlobalCppNames.GetFunctionName(conversion));
        using (context.Emitter.Writer.Parentheses())
        {
            if (isByRefParam && paramType != null)
            {
                context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempAddress);
                using (context.Emitter.Writer.InlineScope("<", ">"))
                {
                    context.Emitter.Dialect.AppendType(ref context, paramType);
                }

                using (context.Emitter.Writer.Parentheses())
                {
                    writeOperand(ref context);
                }
            }
            else
            {
                writeOperand(ref context);
            }
        }
    }

    private static IMethodSymbol SubstituteStructConversion(IMethodSymbol conversion, ref TranspileContext context)
    {
        if (context.Emitter.CurrentStructType is { IsGenericType: true } currentStruct &&
            conversion.ContainingType is { IsGenericType: true } containingType &&
            !containingType.IsEqualTo(currentStruct) &&
            containingType.OriginalDefinition.IsEqualTo(currentStruct.OriginalDefinition))
        {
            foreach (var member in currentStruct.GetMembers(conversion.Name))
            {
                if (member is IMethodSymbol { MethodKind: MethodKind.Conversion } candidate &&
                    candidate.OriginalDefinition.IsEqualTo(conversion.OriginalDefinition))
                {
                    return candidate;
                }
            }
        }

        return conversion;
    }
}
