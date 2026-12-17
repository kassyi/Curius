namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes a collection expression by its target type, and the braced list of an initializer, as C++.
/// </summary>
internal static class CollectionExpressionTranspiler
{
    private const string StructWithAddNotSupportedYet =
        "a collection expression whose target is a struct with Add (not supported yet)";

    /// <summary>
    /// Writes <paramref name="node"/>: storage filled by the statement prelude, a braced list, or a placeholder with a
    /// diagnostic for a target that device code cannot represent.
    /// </summary>
    public static void Transpile(CollectionExpressionSyntax node, ref TranspileContext context)
    {
        var target = CollectionExpressionTargets.Classify(node, context.Query.SemanticModel);
        switch (target.Kind)
        {
            // No 'new' is written, but C# creates a class or an interface value (List<T>, a read-only list, the class
            // that a builder returns), which device code cannot represent
            case CollectionExpressionTargetKind.HeapObject:
                context.Reporter.Fail(
                    CuriusDiagnostics.ObjectCreationNotSupported, node,
                    GpuCodeConstraints.FormatCollectionExpressionTarget(target.Type));
                context.Visitor.AppendUnsupportedPlaceholder(node);
                return;
            // A braced list would not call Add: it is a wrong value or a build error
            case CollectionExpressionTargetKind.AddCalls:
                context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, StructWithAddNotSupportedYet);
                context.Visitor.AppendUnsupportedPlaceholder(node);
                return;
            case CollectionExpressionTargetKind.TypeParameter:
                throw new InvalidOperationException(
                    $"A collection expression has the target type parameter '{target.Type}', which no closed copy leaves.");
            // A collection expression converted to a span or an array outside a stack array declaration fills its storage
            case CollectionExpressionTargetKind.Storage or CollectionExpressionTargetKind.Builder
                when StackAllocEmitter.TryEmit(node, ref context):
                return;
            default:
                AppendBracedList(node.Elements, ref context);
                return;
        }
    }

    /// <summary>Writes <c>{ a, b }</c>, each element converted as C# converts it to the element type.</summary>
    public static void AppendBracedList<TNode>(SeparatedSyntaxList<TNode> elements, ref TranspileContext context)
        where TNode : SyntaxNode
    {
        using (context.Emitter.Writer.Braces())
        {
            context.Emitter.Writer.Append(' ');
            for (var i = 0; i < elements.Count; i++)
            {
                context.Emitter.Writer.AppendIf(i > 0, ", ");

                // An element that C# converts to the element type is written converted: a braced list rejects a
                // narrowing conversion (#897)
                switch (elements[i])
                {
                    case ExpressionElementSyntax element:
                        ArithmeticConversionsEmitter.AppendElement(element.Expression, ref context);
                        break;
                    case ExpressionSyntax expression:
                        ArithmeticConversionsEmitter.AppendElement(expression, ref context);
                        break;
                    default:
                        context.Visitor.Visit(elements[i]);
                        break;
                }
            }

            context.Emitter.Writer.Append(' ');
        }
    }
}
