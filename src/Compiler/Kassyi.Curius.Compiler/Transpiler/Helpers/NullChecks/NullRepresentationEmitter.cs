namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Writes C++ null tests, coalesce (<c>??</c>), and coalesce assignments (<c>??=</c>) using
/// <see cref="NullRepresentation"/>.
/// </summary>
internal static class NullRepresentationEmitter
{
    /// <summary>
    /// Emits <c>(&lt;operand&gt;.data == nullptr)</c> (or <c>(!&lt;operand&gt;.HasValue)</c> for a
    /// <c>System_Nullable&lt;T&gt;</c>), or the negated test when <paramref name="isNull"/> is false.
    /// </summary>
    /// <remarks>
    /// A non-empty stack array local is a C++ array, which has no <c>data</c> member; C# never gives null for it either
    /// (it is created by its declaration and cannot be reassigned, CURI0091), so the test is the constant. An empty stack
    /// span (<c>stackalloc T[0]</c>, <c>[]</c>) is emitted as <c>CuriusArray&lt;T&gt;{}</c> whose <c>data</c> is
    /// <c>nullptr</c>, matching C# where an empty span equals <c>null</c>.
    /// </remarks>
    public static void AppendNullTest(ExpressionSyntax operand, bool isNull, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        operand = NullRepresentation.SkipNullPreservingConversions(operand, model);
        if (StackArrayLocals.NeedsView(operand, model))
        {
            context.Emitter.Writer.Append(isNull ? "false" : "true");
            return;
        }

        var isNullableStruct = NullRepresentation.GetNullForm(model.GetTypeSymbol(operand)) == NullForm.NullableValue;

        using (context.Emitter.Writer.Parentheses())
        {
            if (isNullableStruct && isNull)
            {
                context.Emitter.Writer.Append('!');
            }

            // .data and .HasValue bind tighter than any operator, so an operand that is not a primary expression is parenthesized
            if (operand is IdentifierNameSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax
                or InvocationExpressionSyntax or ThisExpressionSyntax)
            {
                context.Visitor.Visit(operand);
            }
            else
            {
                using (context.Emitter.Writer.Parentheses())
                {
                    context.Visitor.Visit(operand);
                }
            }

            context.Emitter.Writer.Append(isNullableStruct
                ? ".HasValue"
                : isNull ? ".data == nullptr" : ".data != nullptr");
        }
    }

    /// <summary>
    /// Emits <c>(__curius_delegate_is_null(&lt;operand&gt;))</c> for the null test of a delegate (the negated
    /// test when <paramref name="isNull"/> is false): a closure is never null, a function pointer is when it is
    /// <c>nullptr</c>, and the null literal of a delegate type is a tag type that is.
    /// </summary>
    public static void AppendDelegateNullTest(ExpressionSyntax operand, bool isNull, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Writer.AppendIf(!isNull, "!");
            context.Emitter.Writer.Append(CuriusInternalNames.Prelude.DelegateIsNull);
            using (context.Emitter.Writer.Parentheses())
            {
                context.Visitor.Visit(operand);
            }
        }
    }

    /// <summary>
    /// Emits <c>&lt;left&gt; ?? &lt;right&gt;</c>:
    /// <c>([&amp;]() { auto tmp = &lt;left&gt;; return tmp.HasValue ? tmp.Value : &lt;right&gt;; })()</c>, casting both
    /// branches to the C# result type when the C++ conditional operator would otherwise promote or narrow. An array
    /// on the left is tested by its <c>data</c> pointer and is the result itself (#880).
    /// </summary>
    public static void AppendCoalesce(ExpressionSyntax left, ExpressionSyntax right, ref TranspileContext context,
        ITypeSymbol? resultType = null)
    {
        const string temp = CuriusInternalNames.Lowering.CoalesceTemp;
        var model = context.Query.SemanticModel;
        var leftType = model.GetTypeSymbol(left);
        var rightType = model.GetTypeSymbol(right);
        if (leftType != null && leftType.IsArrayLikeType())
        {
            AppendArrayCoalesce(left, right, ref context);
            return;
        }

        var castResult = NullRepresentation.CoalesceCastsToResult(leftType, rightType, resultType);

        using (context.Emitter.Writer.ImmediatelyInvokedLambda())
        {
            context.Emitter.Writer.Append($"auto {temp} = ");
            context.Visitor.Visit(left);
            context.Emitter.Writer.AppendLine(";");

            context.Emitter.Writer.Append($"return {temp}.HasValue ? ");
            if (castResult && resultType != null)
            {
                AppendStaticCast(ref context, resultType);
                context.Emitter.Writer.Append($"{temp}.Value) : ");
                AppendStaticCast(ref context, resultType);
                context.Visitor.Visit(right);
                context.Emitter.Writer.Append(')');
            }
            else
            {
                context.Emitter.Writer.Append($"{temp}.Value : ");
                context.Visitor.Visit(right);
            }

            context.Emitter.Writer.AppendLine(";");
        }
    }

    // ([&]() { auto tmp = <left>; return tmp.data != nullptr ? tmp : <right>; }()); a non-empty stack array is never
    // null (AppendNullTest), so it is the result and the right side is not evaluated, as in C#
    private static void AppendArrayCoalesce(ExpressionSyntax left, ExpressionSyntax right, ref TranspileContext context)
    {
        const string temp = CuriusInternalNames.Lowering.CoalesceTemp;
        var model = context.Query.SemanticModel;
        var operand = NullRepresentation.SkipNullPreservingConversions(left, model);
        if (StackArrayLocals.NeedsView(operand, model))
        {
            context.Visitor.Visit(left);
            return;
        }

        using (context.Emitter.Writer.ImmediatelyInvokedLambda())
        {
            context.Emitter.Writer.Append($"auto {temp} = ");
            context.Visitor.Visit(left);
            context.Emitter.Writer.AppendLine(";");
            context.Emitter.Writer.Append($"return {temp}.data != nullptr ? {temp} : ");
            context.Visitor.Visit(right);
            context.Emitter.Writer.AppendLine(";");
        }
    }

    private static void AppendStaticCast(ref TranspileContext context, ITypeSymbol type)
    {
        context.Emitter.Writer.Append("static_cast<");
        context.Emitter.Dialect.AppendType(ref context, type);
        context.Emitter.Writer.Append(">(");
    }

    /// <summary>
    /// Emits <c>&lt;left&gt; ??= &lt;right&gt;</c>:
    /// <c>([&amp;]() {
    /// auto&amp; t = &lt;left&gt;; return !t.HasValue ? (t = &lt;right&gt;).Value : t.Value;
    /// })()</c>, whose value has the type C# gives it: the underlying type when <paramref name="node"/> is a
    /// <c>Nullable&lt;T&gt;</c> target whose right side converts to <c>T</c> (#1101), the nullable type otherwise
    /// (<c>!t.HasValue ? (t = &lt;right&gt;) : t</c>). The lambda returns a copy, as C# reads the value once.
    /// </summary>
    /// <remarks>
    /// An array is tested by its <c>data</c> pointer and is the value itself (#880):
    /// <c>return t.data == nullptr ? (t = &lt;right&gt;) : t;</c>.
    /// A target in a field at an unaligned offset of a packed struct is not bound by reference: the struct around it is
    /// bound (<see cref="EvaluationOrder.DeclareLocation"/>) and the field is read and written through it, so that the
    /// lambda returns a copy and the C++ never refers to the misaligned field; the value of the assignment is read from
    /// the field again (<c>(t = &lt;right&gt;, t.Value)</c>), as the reference the assignment returns is taken to be
    /// aligned.
    /// </remarks>
    public static void AppendCoalesceAssignment(AssignmentExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        // No type, no shape: writing the nullable form for an unresolved type would fail the C++ build far from the cause
        var targetType = model.GetTypeSymbol(node.Left) ?? throw new InvalidOperationException(
            $"The type of the ??= target '{node.Left}' did not resolve.");
        var valueType = model.GetTypeSymbol(node) ?? throw new InvalidOperationException(
            $"The type of the ??= expression '{node}' did not resolve.");
        var isArray = targetType.IsArrayLikeType();
        var valueIsUnderlying = NullRepresentation.CoalesceAssignmentReadsUnderlying(targetType, valueType);
        var valueSuffix = valueIsUnderlying ? ".Value" : "";
        var copiesByBytes = UnalignedValueRead.IsCopiedType(valueIsUnderlying ? valueType : targetType);

        // [WHY] A target at an unaligned offset of a packed struct is not bound by a reference, which C++ reads and
        // writes with the alignment of its type (CUDA error 716): the struct around it is bound, and the target is
        // selected from it wherever it is read or written, as in a compound assignment. The value is a copy, for the
        // same reason
        var writer = context.Emitter.Writer;
        var unaligned = (UnalignedMemberPath.TryFind(node.Left, model, context.Emitter.Dialect,
                             context.Emitter.UnalignedReferences, out var path) &&
                         (path.Base is not null || context.Emitter.StructSelf.Type is not null)) ||
                        UnalignedForms.IsUnaligned(node.Left, ref context);
        using (writer.ImmediatelyInvokedLambda(isArray && !unaligned ? "decltype(auto)" : null))
        {
            var location = default(EvaluationOrder.LocationTemp);
            if (unaligned)
            {
                location = EvaluationOrder.DeclareLocation(ref context, node.Left);
            }
            else
            {
                writer.Append($"auto& {CuriusInternalNames.Lowering.CoalesceTarget} = ");
                context.Visitor.Visit(node.Left);
                writer.AppendLine(";");
            }

            writer.Append("return ");
            writer.AppendIf(!isArray, "!");
            AppendCoalesceTarget(ref context, unaligned, in location);
            writer.Append(isArray ? ".data == nullptr" : ".HasValue").Append(" ? ");
            using (writer.Parentheses())
            {
                AppendCoalesceTarget(ref context, unaligned, in location);
                writer.Append(" = ");
                context.Visitor.Visit(node.Right);
                if (unaligned)
                {
                    // The assignment returns a reference that C++ takes to be aligned: the value is read from the
                    // target
                    writer.Append(", ");
                    AppendCoalesceValue(ref context, unaligned, in location, valueSuffix, copiesByBytes);
                }
            }

            writer.AppendIf(!unaligned, valueSuffix);
            writer.Append(" : ");
            AppendCoalesceValue(ref context, unaligned, in location, valueSuffix, copiesByBytes);
            writer.AppendLine(";");
        }
    }

    // The value of the target: its .Value member, or all of it
    private static void AppendCoalesceValue(ref TranspileContext context, bool unaligned,
        in EvaluationOrder.LocationTemp location, string valueSuffix, bool copiesByBytes)
    {
        if (unaligned)
        {
            // The .Value of an unaligned Nullable<struct> is a struct that lies unaligned itself
            EvaluationOrder.AppendValue(ref context, in location, valueSuffix, copiesByBytes);
            return;
        }

        AppendCoalesceTarget(ref context, unaligned, in location);
        context.Emitter.Writer.Append(valueSuffix);
    }

    // The reference that holds the target, or the target selected from the struct around it
    private static void AppendCoalesceTarget(ref TranspileContext context, bool unaligned,
        in EvaluationOrder.LocationTemp location)
    {
        if (unaligned)
        {
            EvaluationOrder.AppendLocation(ref context, in location);
        }
        else
        {
            context.Emitter.Writer.Append(CuriusInternalNames.Lowering.CoalesceTarget);
        }
    }
}
