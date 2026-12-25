using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles array or pointer indexing and element access expressions into target dialect bracket notation (<c>expr[index]</c>).
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class ElementAccessExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<ElementAccessExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="ElementAccessExpressionTranspilerRule"/>.
    /// </summary>
    public ElementAccessExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        // An indexer of a struct is a call of its accessor function, whatever its number of arguments
        if (StructIndexerEmitter.TryTranspileAccess(node, ref context))
        {
            return;
        }

        if (node.ArgumentList.Arguments.Count > 1)
        {
            // C++17 reads a comma inside [] as the comma operator (#613)
            var reason = context.Query.SemanticModel.GetTypeSymbol(node.Expression) is IArrayTypeSymbol { Rank: > 1 }
                ? GpuCodeConstraints.MultidimensionalArray
                : GpuCodeConstraints.MultiArgumentIndexer;
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, reason);
            return;
        }

        // A vector has no C++ subscript (CURI0109)
        if (UnmappedVectorIndexer.Classify(node, context.Query.SemanticModel, context.Emitter.Dialect) is { } plan)
        {
            context.Reporter.Fail(plan.Descriptor, node, plan.MessageArgs);
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        // A string exists on the device only as a constant, null or a parameter; C# indexes it by UTF-16 code unit
        if (ConstantStringElement.TryAppend(node, ref context) ||
            DeviceStringEmitter.TryAppendElement(node, ref context))
        {
            return;
        }

        // An element of a null array throws NullReferenceException in C# (#706), after the index is evaluated
        if (ArrayNullCheckEmitter.TryAppendCheckedElement(node, ref context))
        {
            return;
        }

        // The operator[] of an [InlineArray] returns a reference to its element, which reads and writes with the alignment
        // of the element: only its address is used where the array may be unaligned
        if (context.Query.SemanticModel.GetTypeSymbol(node.Expression)?.HasAttribute(KnownAttributes.InlineArray) == true &&
            UnalignedForms.IsUnaligned(node, ref context))
        {
            if (!UnalignedForms.TryAppendValueCopy(node, ref context))
            {
                UnalignedAddress.AppendWrapper(node, ref context);
                UnalignedForms.AppendTarget(ref context);
            }

            return;
        }

        AppendElement(node, ref context);
    }

    private static void AppendElement(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        // C++17 sequences E1[E2], but MSVC does not when operator[] is a member function (an [InlineArray], a span)
        if (RefBindings.IsReceiverRebound(node, context.Query.SemanticModel))
        {
            AppendElementOfBoundReceiver(node, ref context);
            return;
        }

        // An element of a stack array or an [InlineArray] goes through the check of its index (ElementBounds)
        context.Visitor.Visit(node.Expression);
        using (context.Emitter.Writer.Brackets())
        {
            if (node.ArgumentList.Arguments.Count > 0)
            {
                ElementBoundsEmitter.AppendIndex(node, ref context);
            }
        }
    }

    // ([&]() -> decltype(auto) { auto&& __curius_seq_0 = <receiver>; auto __curius_seq_1 = <index>;
    //   return __curius_seq_0[__curius_seq_1]; }())
    // The value of an array or a pointer is read before the index; any other receiver is the variable itself. An element
    // of an [InlineArray] that is a value is returned by value: the array is a temporary of the sequence
    private static void AppendElementOfBoundReceiver(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var index = node.ArgumentList.Arguments[0].Expression;
        if (ArrayNullCheck.IsIndexOrRange(index, model))
        {
            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerReceiverInterference, ref context);
            return;
        }

        var plan = ArrayNullCheckEmitter.PlanElementStore(node, model, context.Emitter.ErrorSites,
            context.Emitter.CurrentMemberName);
        var writer = context.Emitter.Writer;
        var isElementOfValue =
            model.GetSafeOperation(node) is IInlineArrayAccessOperation element && !element.IsVariable();
        using var sequence = EvaluationOrder.BeginSequence(writer, isElementOfValue ? null : "decltype(auto)");
        var receiver = EvaluationOrder.DeclareTemp(ref context, node.Expression,
            reference: plan.BindsArrayByReference ||
                       model.GetTypeSymbol(node.Expression) is not (IArrayTypeSymbol or IPointerTypeSymbol));
        var indexTemp = EvaluationOrder.BeginDeclaration(ref context);
        ArrayElementIndex.Append(index, ref context);
        writer.AppendLine(";");
        sequence.Return();
        ArrayNullCheckEmitter.AppendElementOfTemps(in plan, receiver, indexTemp, writer);
    }
}
