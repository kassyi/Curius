using Kassyi.Curius.Compiler.Transpiler.Frames;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.StackArrays;

/// <summary>
/// Writes a <c>stackalloc</c>, collection expression or array creation outside the declaration of a stack array local
/// (<see cref="StackArrayClassifier"/>). C++ cannot declare a named array inside an expression, so the statement prelude
/// declares an uninitialized storage <c>__curius_stackalloc_&lt;n&gt;</c> before the statement, and the expression fills it
/// where C# evaluates it: every evaluation zeroes or initializes it again, and the elements are evaluated in their C# order
/// among the other operands. In a native state machine the storage is a member of the frame instead
/// (<see cref="FrameSlotKind.StackStorage"/>), since a local of one state ends when the thread suspends and the array
/// may be read in a later state: the expression then fills <c>__curius_ctx-&gt;__curius_stackalloc_&lt;n&gt;</c>.
/// </summary>
internal static class StackAllocEmitter
{
    // Only this emitter spells the storage names
    private const string StoragePrefix = "__curius_stackalloc_";

    /// <summary>The name of the storage number <paramref name="number"/>, as a local or as a member of the frame.</summary>
    public static string StorageName(int number) => StoragePrefix + number;

    // <element type> __curius_stackalloc_<n>[<length>];
    // Nothing for a storage that the frame holds
    public static void DeclareStorage(SyntaxNode node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (!StackArrayClassifier.NeedsStorage(node, model) ||
            !StackArrayClassifier.TryClassify(node, model, out var allocation, out _, out _) ||
            allocation.Length == 0 ||
            IsInFrame(node, ref context))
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

        string storage;
        if (TryGetFrameStorage(node, ref context, out var member))
        {
            storage = $"{CuriusInternalNames.StateMachine.Context}->{member}";
        }
        else if (context.Emitter.StackAllocStorages.TryGetValue(node, out var number))
        {
            storage = StorageName(number);
        }
        else
        {
            Fail(node, node, StackArrayClassifier.OutsideStatement, ref context);
            return;
        }

        if (allocation.Elements is { } elements)
        {
            AppendFilledSpan(storage, elements, ref context);
            return;
        }

        // A C# array is zeroed whatever the attribute says; only a stackalloc is not under [SkipLocalsInit]
        var view = node is not (StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax) ||
                   context.Query.SemanticModel.AreLocalsZeroedAt(node)
            ? CuriusInternalNames.Prelude.StackAllocZero
            : CuriusInternalNames.Prelude.StackAllocSpan;
        context.Emitter.Writer.Append($"{view}({storage})");
    }

    // Whether the frame of the state machine holds the storage of node, so that the statement prelude declares none. A
    // value of the body of the state machine that the frame does not hold would end with its state: a missing slot is an
    // internal error, not a local
    private static bool IsInFrame(SyntaxNode node, ref TranspileContext context)
    {
        if (TryGetFrameStorage(node, ref context, out _))
        {
            return true;
        }

        if (context.Emitter.FrameStackStorages is not null &&
            StackStorageKey.TryCreate(node, context.Query.SemanticModel.Compilation, out _) &&
            !StackStorageSlots.IsInNestedBody(node))
        {
            throw new InvalidOperationException(
                $"No frame storage for the array value '{node.Kind()}' at {node.SpanStart}.");
        }

        return false;
    }

    private static bool TryGetFrameStorage(SyntaxNode node, ref TranspileContext context,
        [NotNullWhen(true)] out string? member)
    {
        member = null;
        return context.Emitter.FrameStackStorages is { } storages &&
               StackStorageKey.TryCreate(node, context.Query.SemanticModel.Compilation, out var key) &&
               storages.TryGetValue(key, out member);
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
    private static void AppendFilledSpan(string storage, SyntaxNode elements, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Parentheses())
        {
            AppendElements(storage, elements, ref context);
            context.Emitter.Writer.Append($"{CuriusInternalNames.Prelude.StackAllocSpan}({storage})");
        }
    }

    // The elements of an initializer or a collection expression (TryClassify leaves only expression elements)
    private static void AppendElements(string storage, SyntaxNode elements, ref TranspileContext context)
    {
        if (elements is InitializerExpressionSyntax initializer)
        {
            for (var i = 0; i < initializer.Expressions.Count; i++)
            {
                AppendElement(storage, i, initializer.Expressions[i], ref context);
            }

            return;
        }

        var collection = (CollectionExpressionSyntax)elements;
        for (var i = 0; i < collection.Elements.Count; i++)
        {
            if (collection.Elements[i] is ExpressionElementSyntax element)
            {
                AppendElement(storage, i, element.Expression, ref context);
            }
        }
    }

    // <storage>[<index>]=<element>,
    private static void AppendElement(string storage, int index, ExpressionSyntax element, ref TranspileContext context)
    {
        context.Emitter.Writer.Append($"{storage}[{index}]=");
        context.Visitor.Visit(element);
        context.Emitter.Writer.Append(',');
    }

    private static void Fail(SyntaxNode node, SyntaxNode problemNode, string problem, ref TranspileContext context)
    {
        context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, problemNode, problem);
        context.Visitor.AppendUnsupportedPlaceholder(node);
    }
}
