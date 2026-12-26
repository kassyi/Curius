using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Writes a read of the value of a <c>Nullable&lt;T&gt;</c> that C# checks, <c>n.Value</c> and the conversion
/// <c>(T)n</c>: <c>__curius_nullable_value(&lt;nullable&gt;, &lt;site&gt;)</c>, a copy of the value, which fails with
/// <see cref="InvalidOperationException"/> without one. Code that has tested <c>HasValue</c> itself (a lifted operator,
/// <c>??</c>, a pattern) reads the field <c>Value</c> of the C++ struct instead.
/// </summary>
internal static class NullableValueEmitter
{
    /// <summary>The text of the error, as .NET gives it.</summary>
    private const string SiteMessage = "Nullable object must have a value.";

    /// <summary>The trap kind of the site ID, which tells the site apart from another trap at the same place.</summary>
    private const string TrapKind = "NullableValue";

    /// <summary>
    /// Writes the checked value of <paramref name="nullable"/>, reported at <paramref name="node"/> (the member access
    /// or the cast).
    /// </summary>
    public static void Append(SyntaxNode node, ExpressionSyntax nullable, ref TranspileContext context) =>
        Append(node, (ref TranspileContext ctx) => AppendOperand(nullable, ref ctx), ref context);

    /// <summary>
    /// Writes the checked value of the <c>Nullable</c> that <paramref name="writeNullable"/> writes, reported at
    /// <paramref name="node"/>.
    /// </summary>
    public static void Append(SyntaxNode node, UserDefinedConversionHelper.WriteOperand writeNullable,
        ref TranspileContext context)
    {
        var site = ArrayNullCheckEmitter.PlanSite(node, null, SiteMessage, TrapKind, ref context);
        var writer = context.Emitter.Writer;
        writer.Append(CuriusInternalNames.Prelude.NullableValue);
        using (writer.Parentheses())
        {
            writeNullable(ref context);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, site);
        }
    }

    // [WHY] The helper takes a reference, which must not refer to a field at an offset its alignment does not divide
    // (CUDA error 716). The visitor writes the copy of such a field by itself (UnalignedValueRead), except of one that
    // is selected through a pointer (p->N), which has no aligned struct around it to name
    private static void AppendOperand(ExpressionSyntax nullable, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var dialect = context.Emitter.Dialect;
        if (UnalignedMemberPath.TryFind(nullable, model, dialect, out _) ||
            !UnalignedMemberPath.LiesUnaligned(nullable, model, dialect) ||
            model.GetTypeSymbol(nullable) is not { } type)
        {
            context.Visitor.Visit(nullable);
            return;
        }

        var writer = context.Emitter.Writer;
        writer.Append(CuriusInternalNames.Prelude.UnalignedCopy).Append('<');
        dialect.AppendType(ref context, type);
        writer.Append(">(static_cast<const void*>(&");
        context.Visitor.Visit(nullable);
        writer.Append("))");
    }
}
