namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the address of a location that its alignment may not divide, for <c>__curius_unaligned_copy</c> and the store
/// back, as the bytes of the aligned (or packed) struct around it and an offset:
/// <c>__curius_unaligned_member(p[0], __builtin_offsetof(S, N.Inner))</c>. The macro <c>offsetof</c> would split the
/// type <c>System_ValueTuple&lt;int, long long&gt;</c> at its comma.
/// </summary>
/// <remarks>
/// [WHY] Not <c>static_cast&lt;const void*&gt;(&amp;p[0].N.Inner)</c>: <c>&amp;p[0].N.Inner</c> is an <c>Inner*</c>, and
/// C++ lets a compiler take an <c>Inner*</c> as aligned. nvcc 13.4 does: it removes the aligned buffer that the bytes are
/// copied to, and reads a field with one <c>ld.global.u32</c> at an odd address (CUDA error 716). No pointer or
/// reference to the type of the location may appear on the way.
/// </remarks>
internal static class UnalignedAddress
{
    /// <summary>
    /// Writes <c>__curius_unaligned_copy&lt;&lt;type&gt;&gt;(&lt;address&gt;)</c>, the value of
    /// <paramref name="location"/> (<see langword="null"/> for a <c>this</c> that is not written).
    /// </summary>
    public static void AppendCopy(ExpressionSyntax? location, ITypeSymbol type, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append(CuriusInternalNames.Prelude.UnalignedCopy).Append('<');
        context.Emitter.Dialect.AppendType(ref context, type);
        writer.Append(">(");
        Append(location, ref context);
        writer.Append(')');
    }

    /// <summary>
    /// Writes <c>__curius_unaligned_at&lt;T&gt;(&lt;address&gt;)</c>, the packed wrapper around <paramref name="location"/>.
    /// </summary>
    public static void AppendWrapper(ExpressionSyntax location, ref TranspileContext context)
    {
        AppendWrapperName(location, ref context);
        using (context.Emitter.Writer.Parentheses())
        {
            Append(location, ref context);
        }
    }

    /// <summary>
    /// Writes <c>__curius_unaligned_at&lt;T&gt;</c> for the type of <paramref name="location"/>, whose address the caller
    /// writes: what a call or a <c>ref</c> conditional selects.
    /// </summary>
    public static void AppendWrapperName(ExpressionSyntax location, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append(CuriusInternalNames.Prelude.UnalignedAt).Append('<');
        context.Emitter.Dialect.AppendType(ref context, context.Query.SemanticModel.GetTypeSymbol(location));
        writer.Append('>');
    }

    /// <summary>
    /// Writes the address of <paramref name="location"/> (<see langword="null"/> for a <c>this</c> that is not written)
    /// as a <c>const void*</c>, or as a <c>const volatile void*</c> for a <c>volatile</c> field, which selects the
    /// overload of the copy that reads it as volatile.
    /// </summary>
    public static void Append(ExpressionSyntax? location, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var model = context.Query.SemanticModel;
        // The fields from the root to the location, the last one first
        var fields = ImmutableArray.CreateBuilder<ISymbol>();
        var root = location;
        var isBehindPointer = false;
        while (root is not null && !IsSpilled(root, ref context) &&
               UnalignedMemberPath.TryGetField(root, model, out var field))
        {
            fields.Add(field);
            if (root.UnwrapParenthesesAndNullForgiving() is not MemberAccessExpressionSyntax access)
            {
                root = null;
                break;
            }

            root = access.Expression;
            if (access.IsKind(SyntaxKind.PointerMemberAccessExpression))
            {
                isBehindPointer = true;
                break;
            }
        }

        var isVolatile = fields.Count > 0 && fields[0] is IFieldSymbol { IsVolatile: true };
        writer.AppendIf(isVolatile, "static_cast<const volatile void*>(");
        fields.Reverse();
        AppendFrom(root, isBehindPointer, fields.ToImmutable(), ref context);
        writer.AppendIf(isVolatile, ")");
    }

    private static bool IsSpilled(ExpressionSyntax expression, ref TranspileContext context) =>
        context.Emitter.SpilledExpressions.ContainsKey(expression) ||
        context.Emitter.SpilledExpressions.ContainsKey(expression.UnwrapParenthesesAndNullForgiving());

    private static void AppendFrom(ExpressionSyntax? root, bool isBehindPointer, ImmutableArray<ISymbol> fields,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var current = root?.UnwrapParenthesesAndNullForgiving();
        if (isBehindPointer && current is not null)
        {
            using (BeginMember(ref context))
            {
                writer.Append('*');
                using (writer.Parentheses())
                {
                    context.Visitor.Visit(current);
                }

                AppendOffset(fields, ref context);
            }

            return;
        }

        var isSpilled = root is not null && IsSpilled(root, ref context);
        if (!isSpilled && (current is null or ThisExpressionSyntax
                ? context.Emitter.UnalignedReferences.IncludesReceiver
                : context.Emitter.UnalignedReferences.Names(current, context.Query.SemanticModel)))
        {
            // A reference that may be unaligned: the root is the packed wrapper around its target
            using (BeginMember(ref context))
            {
                UnalignedForms.AppendReferenced(current, ref context);
                writer.Append(", __builtin_offsetof(std::remove_reference_t<decltype(");
                UnalignedForms.AppendReferenced(current, ref context);
                writer.Append(")>, ").Append(CuriusInternalNames.Prelude.UnalignedTarget);
                EvaluationOrder.AppendMembers(ref context, fields);
                writer.Append(')');
            }

            return;
        }

        if (!isSpilled && current is ElementAccessExpressionSyntax element && IsInlineArrayElement(element, ref context))
        {
            AppendElement(element, fields, ref context);
            return;
        }

        if (fields.IsEmpty)
        {
            // What a ref conditional or a call selects, a local or a temporary: no struct around it can be named
            writer.Append("static_cast<const void*>(&");
            VisitLocation(current, ref context);
            writer.Append(')');
            return;
        }

        using (BeginMember(ref context))
        {
            if (current is null or ThisExpressionSyntax || isSpilled ||
                context.Query.SemanticModel.GetSafeOperation(current).IsVariable())
            {
                VisitLocation(current, ref context);
            }
            else
            {
                // [WHY] C++17 takes no address of a member of an xvalue (new PA { ... }.A); the temporary lives until the
                // end of the full expression, which the copy ends within
                writer.Append("*").Append(CuriusInternalNames.Prelude.TempAddress);
                using (writer.Parentheses())
                {
                    context.Visitor.Visit(current);
                }
            }

            AppendOffset(fields, ref context);
        }
    }

    // Writes location as the variable, also where C# reads its value
    private static void VisitLocation(ExpressionSyntax? location, ref TranspileContext context)
    {
        var outer = context.Emitter.BoundUnalignedLocation;
        context.Emitter.BoundUnalignedLocation = location?.UnwrapParenthesesAndNullForgiving();
        UnalignedForms.AppendLocation(location, ref context);
        context.Emitter.BoundUnalignedLocation = outer;
    }

    private static bool IsInlineArrayElement(ElementAccessExpressionSyntax element, ref TranspileContext context) =>
        element.ArgumentList.Arguments.Count == 1 &&
        context.Query.SemanticModel.GetTypeSymbol(element.Expression)?.HasAttribute(KnownAttributes.InlineArray) == true &&
        !RefBindings.IsReceiverRebound(element, context.Query.SemanticModel);

    // static_cast<const void*>(&static_cast<const unsigned char*>(<array>)[(<index>)*sizeof(<element>)+offsetof(...)]): a
    // subscript, so that C++17 evaluates the array before the index, as C# does
    private static void AppendElement(ElementAccessExpressionSyntax element, ImmutableArray<ISymbol> fields,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append("static_cast<const void*>(&static_cast<const unsigned char*>(");
        Append(element.Expression, ref context);
        writer.Append(")[static_cast<size_t>(");
        ElementBoundsEmitter.AppendIndex(element, ref context);
        writer.Append(")*sizeof(");
        context.Emitter.Dialect.AppendType(ref context, context.Query.SemanticModel.GetTypeSymbol(element));
        writer.Append(')');
        if (!fields.IsEmpty)
        {
            writer.Append('+');
            AppendOffsetOf(fields, ref context);
        }

        writer.Append("])");
    }

    /// <summary>
    /// Writes the address of <paramref name="field"/>, reached through <paramref name="path"/> from the struct that the
    /// C++ name <paramref name="root"/> is, in the form of <see cref="AppendCopy"/>.
    /// </summary>
    public static void AppendOfName(string root, ImmutableArray<IFieldSymbol> path, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var isVolatile = path[path.Length - 1].IsVolatile;
        writer.AppendIf(isVolatile, "static_cast<const volatile void*>(");
        using (BeginMember(ref context))
        {
            writer.Append(root);
            AppendOffset(path.CastArray<ISymbol>(), ref context);
        }

        writer.AppendIf(isVolatile, ")");
    }

    /// <summary>
    /// Writes the address of <paramref name="member"/> (<c>.Value</c>, or empty for all of it) of a bound
    /// <paramref name="location"/>: a <c>void*</c>, or a <c>const void*</c> when C++ knows the struct as <c>const</c>, so
    /// that a store back planned on it is a C++ compile error.
    /// </summary>
    public static void Append(in EvaluationOrder.LocationTemp location, string member, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (BeginMember(ref context))
        {
            EvaluationOrder.AppendTempName(writer, location.Temp);
            writer.Append(", __builtin_offsetof(std::remove_cv_t<std::remove_reference_t<decltype(");
            EvaluationOrder.AppendTempName(writer, location.Temp);
            writer.Append(")>>, ");
            if (location.Path is { } path)
            {
                EvaluationOrder.AppendMembers(ref context, path.Members, isFirstSelected: false);
            }
            else
            {
                writer.Append(CuriusInternalNames.Prelude.UnalignedTarget);
            }

            writer.Append(member).Append(')');
        }
    }

    /// <summary>
    /// Writes the address of <paramref name="backingField"/> of the <c>this</c> of an unaligned form.
    /// </summary>
    public static void AppendBackingField(CppName backingField, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (BeginMember(ref context))
        {
            UnalignedForms.AppendReferenced(null, ref context);
            writer.Append(", __builtin_offsetof(std::remove_reference_t<decltype(");
            UnalignedForms.AppendReferenced(null, ref context);
            writer.Append(")>, ").Append(CuriusInternalNames.Prelude.UnalignedTarget).Append('.');
            writer.AppendCppName(backingField);
            writer.Append(')');
        }
    }

    private static SourceWriterInlineScope BeginMember(ref TranspileContext context) =>
        context.Emitter.Writer.InlineScope($"{CuriusInternalNames.Prelude.UnalignedMember}(", ")");

    // , offsetof(<struct>, <a>.<b>)
    private static void AppendOffset(ImmutableArray<ISymbol> fields, ref TranspileContext context)
    {
        context.Emitter.Writer.Append(", ");
        AppendOffsetOf(fields, ref context);
    }

    private static void AppendOffsetOf(ImmutableArray<ISymbol> fields, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append("__builtin_offsetof(");
        context.Emitter.Dialect.AppendType(ref context, fields[0].ContainingType);
        writer.Append(", ");
        EvaluationOrder.AppendMembers(ref context, fields, isFirstSelected: false);
        writer.Append(')');
    }
}
