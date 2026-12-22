using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// Spells the element of an array and the <c>Length</c> of an array as the syntax route does: through the null
/// check of the array when the decision has a site, with the site planned before the receiver is written.
/// </summary>
internal static class IrCppElementWriter
{
    /// <summary>
    /// Writes <paramref name="element"/>: <c>__curius_array_at(&lt;array&gt;, &lt;index&gt;, &lt;site&gt;)</c> when
    /// the array is checked, <c>&lt;array&gt;[&lt;index&gt;]</c> otherwise, with an index that C# converts to
    /// <see cref="ulong"/> in <c>__curius_array_index_u64(&lt;index&gt;)</c>.
    /// </summary>
    public static void WriteElement(IrElementReference element, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        var decided = element.Decided;
        // The syntax route plans the site when it enters the element, before the array and the index
        NullCheckSite? site = decided.Site is { } errorSite ? context.Outputs.PlanSite(errorSite) : null;
        if (site is { } checkedSite)
        {
            writer.Append(CuriusInternalNames.Prelude.ArrayAt);
            using (writer.Parentheses())
            {
                IrCppExpressionWriter.Write(element.Receiver, in context);
                writer.Append(", ");
                WriteIndex(element, in context);
                writer.Append(", ");
                NullCheckSiteWriter.AppendSite(writer, checkedSite);
            }

            return;
        }

        IrCppExpressionWriter.Write(element.Receiver, in context);
        using (writer.Brackets())
        {
            WriteIndex(element, in context);
        }
    }

    /// <summary>
    /// Writes the <c>Length</c> of an array: <c>__curius_array_ref(&lt;array&gt;, &lt;site&gt;)</c> when the array
    /// is checked, the array otherwise, then the member name the plan of names gives.
    /// </summary>
    /// <exception cref="InvalidOperationException">The node has no receiver.</exception>
    public static void WriteArrayLength(IrPropertyReference length, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        var receiver = length.Receiver ??
                       throw new InvalidOperationException("The Length of an array is read through the array.");
        NullCheckSite? site = length.Decided.ReceiverSite is { } errorSite
            ? context.Outputs.PlanSite(errorSite)
            : null;
        if (site is { } checkedSite)
        {
            writer.Append(CuriusInternalNames.Prelude.ArrayRef);
            using (writer.Parentheses())
            {
                IrCppExpressionWriter.Write(receiver, in context);
                writer.Append(", ");
                NullCheckSiteWriter.AppendSite(writer, checkedSite);
            }
        }
        else
        {
            IrCppExpressionWriter.Write(receiver, in context);
        }

        writer.Append('.').Append(context.Names.MemberName(length));
    }

    private static void WriteIndex(IrElementReference element, in IrCppContext context)
    {
        if (!element.Decided.IndexNeedsOverflowCheck)
        {
            IrCppExpressionWriter.Write(element.Index, in context);
            return;
        }

        var writer = context.Environment.Writer;
        writer.Append(CuriusInternalNames.Prelude.ArrayIndexU64);
        using (writer.Parentheses())
        {
            IrCppExpressionWriter.Write(element.Index, in context);
        }
    }
}
