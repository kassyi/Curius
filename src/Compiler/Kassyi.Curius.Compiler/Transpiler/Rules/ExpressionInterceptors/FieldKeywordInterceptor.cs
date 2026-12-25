using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionInterceptors;

/// <summary>
/// Writes the <c>field</c> keyword in an accessor of a struct property as the backing field of the property
/// (<c>__curius_bf_&lt;property&gt;</c>, <see cref="CppNameResolver"/>), a member of the struct whose member function
/// the accessor is. The keyword is recognized by <see cref="FieldKeywordExpression"/>.
/// </summary>
internal sealed class FieldKeywordInterceptor : IExpressionInterceptor
{
    /// <inheritdoc />
    public bool TryAppend(ExpressionSyntax expression, ref TranspileContext context)
    {
        if (!FieldKeywordExpression.TryGetBackingField(expression, context.Query.SemanticModel, out var field))
        {
            return false;
        }

        if (context.Emitter.StructSelf.Form != SelfForm.ReceiverParameter)
        {
            CppNameResolver.AppendSymbolName(field, ref context);
            return true;
        }

        // The unaligned form of the accessor is a free function (StructPropertyEmitter.WriteUnalignedForm); a struct is
        // copied out of the field by its bytes, as one read out of any unaligned field is (UnalignedValueRead)
        var writer = context.Emitter.Writer;
        if (UnalignedValueRead.IsCopiedType(field.Type) &&
                       UnalignedValueRead.IsReadAsValue(expression, context.Query.SemanticModel))
        {
            writer.Append(CuriusInternalNames.Prelude.UnalignedCopy).Append('<');
            context.Emitter.Dialect.AppendType(ref context, field.Type);
            writer.Append(">(");
            UnalignedAddress.AppendBackingField(CppNameResolver.Resolve(field, field.Name, context.Emitter.Dialect),
                ref context);
            writer.Append(')');
            return true;
        }

        ThisExpressionTranspilerRule.AppendSelf(ref context);
        writer.Append('.');
        CppNameResolver.AppendSymbolName(field, ref context);
        return true;
    }
}
