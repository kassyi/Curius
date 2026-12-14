namespace Kassyi.Curius.Compiler.Transpiler.Helpers.StackArrays;

/// <summary>
/// Writes a <c>stackalloc</c> or collection expression outside the declaration of a stack array local
/// (<see cref="StackArrayClassifier"/>). C++ cannot declare a named array inside an expression, so the statement prelude
/// declares an uninitialized storage <c>__curius_stackalloc_&lt;n&gt;</c> before the statement, and the expression fills it
/// where C# evaluates it: every evaluation zeroes or initializes it again, and the elements are evaluated in their C# order
/// among the other operands.
/// </summary>
internal static class StackAllocEmitter
{
    // Only this emitter spells the storage names
    private const string StoragePrefix = "__curius_stackalloc_";

    // <element type> __curius_stackalloc_<n>[<length>];
    public static void DeclareStorage(SyntaxNode node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (!StackArrayClassifier.NeedsStorage(node, model) ||
            !StackArrayClassifier.TryClassify(node, model, out var allocation, out _, out _) ||
            allocation.Length == 0)
        {
            return;
        }

        var number = ++context.Emitter.StackAllocCounter;
        context.Emitter.StackAllocStorages[node] = number;
        StructOrdering.RegisterUsedStructIfApplicable(allocation.ElementType, ref context);
        context.Emitter.Dialect.AppendType(ref context, allocation.ElementType);
        context.Emitter.Writer.AppendLine($" {StoragePrefix}{number}[{allocation.Length}];");
    }

    /// <summary>
    /// Writes the value of <paramref name="node"/>; false for a collection expression that needs no storage, which the
    /// caller writes as an initializer list.
    /// </summary>
    /// <remarks>
    /// <code>
    /// Len(stackalloc int[4])            ->  Len(__curius_stackalloc_zero(__curius_stackalloc_0))
    /// Sum(stackalloc int[] { A(), B() })  ->  Sum((__curius_stackalloc_1[0]=A(),__curius_stackalloc_1[1]=B(),__curius_stackalloc_span(__curius_stackalloc_1)))
    /// Len(stackalloc int[0])            ->  Len(CuriusArray&lt;int&gt;())     (nullptr for a pointer)
    /// </code>
    /// Under <c>[SkipLocalsInit]</c> a <c>stackalloc</c> without an initializer is not zeroed:
    /// <c>__curius_stackalloc_span(storage)</c>. A collection expression of a <c>[CollectionBuilder]</c> type passes
    /// the span to its builder, as C# does:
    /// <code>
    /// Coll c = [A(), B()]  ->  Coll c = Create((__curius_stackalloc_2[0]=A(),__curius_stackalloc_2[1]=B(),
    ///                                           __curius_stackalloc_span(__curius_stackalloc_2)))
    /// </code>
    /// </remarks>
    public static bool TryEmit(SyntaxNode node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (node is CollectionExpressionSyntax && !StackArrayClassifier.NeedsStorage(node, model))
        {
            return false;
        }

        if (!StackArrayClassifier.TryClassify(node, model, out var allocation, out var problemNode, out var problem))
        {
            Fail(node, problemNode, problem, ref context);
            return true;
        }

        if (allocation.Builder is not { } builder)
        {
            AppendSpan(node, allocation, ref context);
            return true;
        }

        // <builder>(<span>)
        if (ImplicitDeviceCall.CheckCallable(node, builder, ref context))
        {
            ImplicitDeviceCall.AppendName(builder, ref context);
            using (context.Emitter.Writer.Parentheses())
            {
                AppendSpan(node, allocation, ref context);
            }
        }

        return true;
    }

    // The span, pointer or array view of <allocation>, filled with its elements
    private static void AppendSpan(SyntaxNode node, StackAllocation allocation, ref TranspileContext context)
    {
        if (allocation.Length == 0)
        {
            AppendEmptySpan(allocation, ref context);
            return;
        }

        if (!context.Emitter.StackAllocStorages.TryGetValue(node, out var number))
        {
            Fail(node, node, StackArrayClassifier.OutsideStatement, ref context);
            return;
        }

        if (allocation.Elements is { } elements)
        {
            AppendFilledSpan(number, elements, ref context);
            return;
        }

        var view = context.Query.SemanticModel.AreLocalsZeroedAt(node)
            ? CuriusInternalNames.Prelude.StackAllocZero
            : CuriusInternalNames.Prelude.StackAllocSpan;
        context.Emitter.Writer.Append($"{view}({StoragePrefix}{number})");
    }

    // nullptr for a pointer, CuriusArray<T>() for a span: no storage
    private static void AppendEmptySpan(StackAllocation allocation, ref TranspileContext context)
    {
        if (allocation.IsPointer)
        {
            context.Emitter.Writer.Append("nullptr");
            return;
        }

        context.Emitter.Writer.Append("CuriusArray<");
        context.Emitter.Dialect.AppendType(ref context, allocation.ElementType);
        context.Emitter.Writer.Append(">()");
    }

    // (<storage>[0]=<e0>,...,__curius_stackalloc_span(<storage>)): a comma sequences the elements in C# order, and an
    // assignment converts each element as C# does (a braced list would reject a narrowing conversion)
    private static void AppendFilledSpan(int number, SyntaxNode elements, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Parentheses())
        {
            AppendElements(number, elements, ref context);
            context.Emitter.Writer.Append($"{CuriusInternalNames.Prelude.StackAllocSpan}({StoragePrefix}{number})");
        }
    }

    // The elements of an initializer or a collection expression (TryClassify leaves only expression elements)
    private static void AppendElements(int number, SyntaxNode elements, ref TranspileContext context)
    {
        if (elements is InitializerExpressionSyntax initializer)
        {
            for (var i = 0; i < initializer.Expressions.Count; i++)
            {
                AppendElement(number, i, initializer.Expressions[i], ref context);
            }

            return;
        }

        var collection = (CollectionExpressionSyntax)elements;
        for (var i = 0; i < collection.Elements.Count; i++)
        {
            if (collection.Elements[i] is ExpressionElementSyntax element)
            {
                AppendElement(number, i, element.Expression, ref context);
            }
        }
    }

    // <storage>[<index>]=<element>,
    private static void AppendElement(int number, int index, ExpressionSyntax element, ref TranspileContext context)
    {
        context.Emitter.Writer.Append($"{StoragePrefix}{number}[{index}]=");
        context.Visitor.Visit(element);
        context.Emitter.Writer.Append(',');
    }

    private static void Fail(SyntaxNode node, SyntaxNode problemNode, string problem, ref TranspileContext context)
    {
        context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, problemNode, problem);
        context.Visitor.AppendUnsupportedPlaceholder(node);
    }
}
