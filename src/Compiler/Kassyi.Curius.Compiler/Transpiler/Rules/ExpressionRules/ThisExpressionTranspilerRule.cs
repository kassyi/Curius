namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles <c>this</c> into <c>(*this)</c> in a struct member function, <c>__curius_self</c> in a lowered struct
/// constructor function, or <c>(*__curius_this)</c> in a struct instance device function, so that <c>this.A</c> keeps
/// the C# member access <c>.</c>. The value of a <c>this</c> that may be unaligned is copied by its bytes
/// (<see cref="UnalignedValueRead"/>).
/// </summary>
public sealed class ThisExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<ThisExpressionSyntax>
{
    /// <inheritdoc />
    public override void Transpile(ThisExpressionSyntax node, ref TranspileContext context)
    {
        if (context.Emitter.UnalignedReferences.IncludesReceiver &&
            UnalignedValueRead.TryPlan(node, context.Query.SemanticModel, context.Emitter.Dialect,
                context.Emitter.UnalignedReferences, out _) &&
            context.Query.SemanticModel.GetTypeSymbol(node) is { } type)
        {
            UnalignedAddress.AppendCopy(node, type, ref context);
            return;
        }

        AppendSelf(ref context);
    }

    /// <summary>
    /// Writes a copy of <see langword="this"/> of type <paramref name="type"/>, for a call that C# makes on a copy
    /// without a <c>this</c> in the source: <c>&lt;type&gt;(&lt;self&gt;)</c>, or a copy by bytes of a receiver that may
    /// be unaligned, which the copy constructor would read with the alignment of the struct.
    /// </summary>
    internal static void AppendSelfCopy(ref TranspileContext context, INamedTypeSymbol type)
    {
        if (UnalignedForms.TryAppendCopy(null, type, ref context))
        {
            return;
        }

        context.Emitter.Dialect.AppendType(ref context, type);
        using (context.Emitter.Writer.Parentheses())
        {
            AppendSelf(ref context);
        }
    }

    /// <summary>
    /// Writes the C++ struct value expression for <see langword="this"/> under the active
    /// <see cref="Emitter.StructSelf"/>.
    /// </summary>
    internal static void AppendSelf(ref TranspileContext context)
    {
        switch (context.Emitter.StructSelf.Form)
        {
            case SelfForm.ConstructorSelf:
                context.Emitter.Writer.Append(CuriusInternalNames.Lowering.ConstructorSelf);
                break;
            case SelfForm.ReceiverParameter:
                context.Emitter.Writer.Append("(*")
                    .Append(CuriusInternalNames.Lowering.ReceiverParameter)
                    .Append(')');
                if (context.Emitter.UnalignedReferences.IncludesReceiver)
                {
                    UnalignedForms.AppendTarget(ref context);
                }

                break;
            default:
                context.Emitter.Writer.Append("(*this)");
                break;
        }
    }
}
