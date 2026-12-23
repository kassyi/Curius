namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the copy of a value that lies in a field at an offset its alignment does not divide
/// (<see cref="UnalignedValueRead"/>):
/// <c>__curius_unaligned_copy&lt;&lt;type&gt;&gt;(
/// static_cast&lt;const void*&gt;(&amp;&lt;holder&gt;.&lt;member&gt;))</c>.
/// </summary>
internal static class UnalignedValueReadEmitter
{
    /// <summary>
    /// Writes the copy of the value of type <paramref name="type"/> that <paramref name="path"/> names.
    /// </summary>
    /// <remarks>
    /// [WHY] The address goes through a <c>const void*</c>, not a <c>T*</c> or a <c>T&amp;</c>: a pointer or reference
    /// to a <c>T</c> at an address that the alignment of <c>T</c> does not divide is undefined behavior in C++, and a
    /// compiler may assume that alignment for the <c>memcpy</c> that reads it. The copy itself has the alignment of
    /// <c>T</c>, so everything that reads it afterwards is safe.
    /// </remarks>
    public static void Append(ref TranspileContext context, in UnalignedMemberPath path, ITypeSymbol type)
    {
        var writer = context.Emitter.Writer;
        writer.Append(CuriusInternalNames.Prelude.UnalignedCopy).Append('<');
        context.Emitter.Dialect.AppendType(ref context, type);
        writer.Append(">(");
        AppendAddress(ref context, in path);
        writer.Append(')');
    }

    /// <summary>
    /// Writes the address of the field that <paramref name="path"/> names, as a <c>const void*</c>:
    /// <c>static_cast&lt;const void*&gt;(&amp;&lt;holder&gt;.&lt;member&gt;)</c>; for a <c>volatile</c> field as a
    /// <c>const volatile void*</c>, which selects the overload of the copy that reads it as volatile.
    /// </summary>
    public static void AppendAddress(ref TranspileContext context, in UnalignedMemberPath path)
    {
        var writer = context.Emitter.Writer;
        writer.Append(GetAddressCast(path.Members[path.Members.Length - 1]));
        if (path.StartsAtReference)
        {
            UnalignedForms.AppendReferenced(path.Base, ref context);
        }
        else if (path.Base is not { } holder)
        {
            Rules.ExpressionRules.ThisExpressionTranspilerRule.AppendSelf(ref context);
        }
        else if (context.Query.SemanticModel.GetSafeOperation(holder).IsVariable())
        {
            context.Visitor.Visit(holder);
        }
        else
        {
            // [WHY] C++17 takes no address of a member of an xvalue (new PA { ... }.A); the temporary lives until the
            // end of the full expression, which the copy ends within
            writer.Append("(*").Append(CuriusInternalNames.Prelude.TempAddress).Append('(');
            context.Visitor.Visit(holder);
            writer.Append("))");
        }

        EvaluationOrder.AppendMembers(ref context, path.Members);
        writer.Append(')');
    }

    /// <summary>
    /// The opening of the cast of the address of <paramref name="field"/> that <c>__curius_unaligned_copy</c> takes, up
    /// to the <c>&amp;</c>: to <c>const void*</c>, or to <c>const volatile void*</c> for a <c>volatile</c> field.
    /// </summary>
    public static string GetAddressCast(ISymbol field) => field is IFieldSymbol { IsVolatile: true }
        ? "static_cast<const volatile void*>(&"
        : "static_cast<const void*>(&";
}
