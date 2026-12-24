namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes a value converted to another type where C++ cannot convert it as a whole: a tuple to a tuple of other element
/// types element by element (C++ has no conversion between two <c>System_ValueTuple</c> specializations), a
/// <c>Nullable</c> to its value or to another <c>Nullable</c>, and a <c>float</c> or <c>double</c> to an integer as
/// .NET converts it (saturating, NaN giving 0).
/// </summary>
/// <remarks>
/// A tuple is evaluated once into a temporary, and the target is built from its converted elements:
/// <c>([&amp;]() { auto __curius_seq_0 = &lt;value&gt;; return System_ValueTuple&lt;long long, long
/// long&gt;{static_cast&lt;long long&gt;(__curius_seq_0.Item1), ...}; }())</c>.
/// </remarks>
internal static class TupleConversions
{
    /// <summary>
    /// Whether the conversion of <paramref name="source"/> to <paramref name="target"/> runs a user-defined operator,
    /// at the top or for an element of a tuple at any depth (a tuple conversion is not user-defined itself).
    /// </summary>
    public static bool HasUserDefinedConversion(ITypeSymbol source, ITypeSymbol target, Compilation compilation)
    {
        ImmutableArray<IMethodSymbol>.Builder? none = null;
        return FindUserDefinedOperators(source, target, compilation, collect: false, ref none);
    }

    /// <summary>
    /// Adds to <paramref name="operators"/> the user-defined operators that the conversion of <paramref name="source"/>
    /// to <paramref name="target"/> runs, at the top or for the elements of a tuple at any depth; returns whether there
    /// is one. The builder is made by the first operator that is added, so that it stays <see langword="null"/> for a
    /// conversion that runs none.
    /// </summary>
    public static bool AddUserDefinedOperators(ITypeSymbol source, ITypeSymbol target, Compilation compilation,
        ref ImmutableArray<IMethodSymbol>.Builder? operators) =>
        FindUserDefinedOperators(source, target, compilation, collect: true, ref operators);

    // Without collect, the search stops at the first operator
    private static bool FindUserDefinedOperators(ITypeSymbol source, ITypeSymbol target, Compilation compilation,
        bool collect, ref ImmutableArray<IMethodSymbol>.Builder? operators)
    {
        if (SymbolEqualityComparer.Default.Equals(source, target))
        {
            return false;
        }

        var conversion = compilation.ClassifyConversion(source, target);
        if (conversion.IsUserDefined)
        {
            if (collect && conversion.MethodSymbol is { } method)
            {
                operators ??= ImmutableArray.CreateBuilder<IMethodSymbol>();
                operators.Add(method);
            }

            return true;
        }

        // A conversion of or to a Nullable converts the value as its underlying conversion does: (Wrapped, int)? to
        // (long, int)? runs the operator of Wrapped for a value that is present (Append unwraps it the same way)
        if (IsNullable(source) || IsNullable(target))
        {
            return FindUserDefinedOperators(source.UnwrapNullable(), target.UnwrapNullable(), compilation, collect,
                ref operators);
        }

        if (source is not INamedTypeSymbol { IsTupleType: true } sourceTuple ||
            target is not INamedTypeSymbol { IsTupleType: true } targetTuple ||
            sourceTuple.TupleElements.Length != targetTuple.TupleElements.Length)
        {
            return false;
        }

        var found = false;
        for (var i = 0; i < sourceTuple.TupleElements.Length; i++)
        {
            if (FindUserDefinedOperators(sourceTuple.TupleElements[i].Type, targetTuple.TupleElements[i].Type,
                    compilation, collect, ref operators))
            {
                found = true;
                if (!collect)
                {
                    return true;
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Writes the value that <paramref name="writeValue"/> writes, of the type <paramref name="source"/>, converted to
    /// <paramref name="target"/>. A user-defined conversion, of the value or of an element, is a call of its function.
    /// </summary>
    /// <param name="site">
    /// Where the failure of a <c>Nullable</c> without a value is reported, when a conversion reads its value.
    /// </param>
    /// <param name="checkedAt">
    /// The expression of an explicit conversion in a checked context, or null: every element conversion that may not
    /// fit its target is then tested (<see cref="CheckedConversionEmitter"/>), as the conversion of a value is.
    /// </param>
    public static void Append(ITypeSymbol source, ITypeSymbol target,
        UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context, SyntaxNode site,
        ExpressionSyntax? checkedAt = null)
    {
        if (SymbolEqualityComparer.Default.Equals(source, target))
        {
            writeValue(ref context);
            return;
        }

        if (context.Query.SemanticModel.Compilation.ClassifyConversion(source, target) is
            {
                IsUserDefined: true,
                MethodSymbol: { } method
            })
        {
            UserDefinedConversionHelper.AppendConversionCall(method, source, writeValue, target, ref context,
                site, checkedAt);
            return;
        }

        if (source is INamedTypeSymbol { IsTupleType: true } sourceTuple &&
            target is INamedTypeSymbol { IsTupleType: true } targetTuple &&
            sourceTuple.TupleElements.Length == targetTuple.TupleElements.Length)
        {
            AppendTuple(sourceTuple, targetTuple, writeValue, ref context, site, checkedAt);
            return;
        }

        switch (IsNullable(source), IsNullable(target))
        {
            case (true, true):
                AppendNullableToNullable(source, target, writeValue, ref context, site, checkedAt);
                return;
            case (true, false):
                AppendValueOfNullable(source, target, writeValue, ref context, site, checkedAt);
                return;
            case (false, true):
                AppendAsNullable(source, target, writeValue, ref context, site, checkedAt);
                return;
            default:
                AppendScalar(source, target, writeValue, ref context, site, checkedAt);
                return;
        }
    }

    // The tuple is evaluated once, and the target built from its converted elements
    private static void AppendTuple(INamedTypeSymbol source, INamedTypeSymbol target,
        UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context,
        SyntaxNode site, ExpressionSyntax? checkedAt)
    {
        using var sequence = EvaluationOrder.BeginSequence(context.Emitter.Writer);
        var number = DeclareValue(writeValue, ref context);
        sequence.Return();
        context.Emitter.Dialect.AppendType(ref context, target);
        AppendElements(source, target, number, 0, ref context, site, checkedAt);
    }

    // HasValue ? T?(<value converted>) : T?()
    private static void AppendNullableToNullable(ITypeSymbol source, ITypeSymbol target,
        UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context,
        SyntaxNode site, ExpressionSyntax? checkedAt)
    {
        var writer = context.Emitter.Writer;
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var number = DeclareValue(writeValue, ref context);
        sequence.Return();
        EvaluationOrder.AppendTempName(writer, number);
        writer.Append(".HasValue ? ");
        context.Emitter.Dialect.AppendType(ref context, target);
        using (writer.Parentheses())
        {
            Append(source.UnwrapNullable(), target.UnwrapNullable(), (ref TranspileContext ctx) =>
            {
                EvaluationOrder.AppendTempName(ctx.Emitter.Writer, number);
                ctx.Emitter.Writer.Append(".Value");
            }, ref context, site, checkedAt);
        }

        writer.Append(" : ");
        context.Emitter.Dialect.AppendType(ref context, target);
        writer.Append("()");
    }

    // An explicit conversion of a Nullable to a value reads its Value, which fails without one
    private static void AppendValueOfNullable(ITypeSymbol source, ITypeSymbol target,
        UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context, SyntaxNode site,
        ExpressionSyntax? checkedAt) =>
        Append(source.UnwrapNullable(), target,
            (ref TranspileContext ctx) => NullableValueEmitter.Append(site, writeValue, ref ctx),
            ref context, site, checkedAt);

    // T?(<value converted to T>)
    private static void AppendAsNullable(ITypeSymbol source, ITypeSymbol target,
        UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context,
        SyntaxNode site, ExpressionSyntax? checkedAt)
    {
        context.Emitter.Dialect.AppendType(ref context, target);
        using (context.Emitter.Writer.Parentheses())
        {
            Append(source, target.UnwrapNullable(), writeValue, ref context, site, checkedAt);
        }
    }

    // A saturating Prelude call where C++ does not convert as .NET does, or a static_cast
    private static void AppendScalar(ITypeSymbol source, ITypeSymbol target,
        UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context,
        SyntaxNode site, ExpressionSyntax? checkedAt)
    {
        // An explicit conversion in a checked context throws for a value that does not fit
        if (checkedAt != null &&
            CheckedConversionEmitter.TryAppend(source, target, null, checkedAt, writeValue, ref context))
        {
            return;
        }

        var writer = context.Emitter.Writer;
        if (IntegerSemantics.GetConversionHelper(source, target, out var needsCast) is { } helper)
        {
            if (needsCast)
            {
                using (writer.Parentheses())
                {
                    context.Emitter.Dialect.AppendType(ref context, target);
                }
            }

            writer.Append(helper);
        }
        else
        {
            writer.Append("static_cast<");
            context.Emitter.Dialect.AppendType(ref context, target);
            writer.Append(">");
        }

        using (writer.Parentheses())
        {
            writeValue(ref context);
        }
    }

    // auto __curius_seq_<n> = <value>;
    private static int DeclareValue(UserDefinedConversionHelper.WriteOperand writeValue, ref TranspileContext context)
    {
        var number = EvaluationOrder.BeginDeclaration(ref context);
        writeValue(ref context);
        context.Emitter.Writer.AppendLine(";");
        return number;
    }

    // {e1, ..., e7, {e8, ...}} from the element <first>, each element of the temporary converted to the target's
    private static void AppendElements(INamedTypeSymbol source, INamedTypeSymbol target, int number, int first,
        ref TranspileContext context, SyntaxNode site, ExpressionSyntax? checkedAt)
    {
        var writer = context.Emitter.Writer;
        var length = target.TupleElements.Length;
        using (writer.Braces())
        {
            var last = Math.Min(first + TupleValues.ItemsBeforeRest, length);
            for (var i = first; i < last; i++)
            {
                writer.AppendIf(i > first, ", ");
                var path = "." + TupleElementNames.SpellIndex(i);
                Append(source.TupleElements[i].Type, target.TupleElements[i].Type, (ref TranspileContext ctx) =>
                {
                    EvaluationOrder.AppendTempName(ctx.Emitter.Writer, number);
                    ctx.Emitter.Writer.Append(path);
                }, ref context, site, checkedAt);
            }

            if (length > first + TupleValues.ItemsBeforeRest)
            {
                writer.Append(", ");
                AppendElements(
                    source, target, number, first + TupleValues.ItemsBeforeRest, ref context, site, checkedAt);
            }
        }
    }

    private static bool IsNullable(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
}
