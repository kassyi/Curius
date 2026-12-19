using Kassyi.Curius.Compiler.Transpiler.Frames;
using Kassyi.Curius.Compiler.Transpiler.Managed;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.StackArrays;

/// <summary>
/// Classifies the <c>stackalloc</c>, collection expressions and array creations that need a storage of their own: the
/// statement prelude declares it (<see cref="StatementPrelude"/>), or the frame of a state machine holds it
/// (<see cref="FrameSlotKind.StackStorage"/>), and the expression fills it (<see cref="StackAllocEmitter"/>). The
/// declaration of a stack array local (<c>Span&lt;int&gt; s = stackalloc int[4]</c>) is its own storage and is not one of
/// them (<c>VariableDeclarationTranspilerRule</c>).
/// </summary>
internal static class StackArrayClassifier
{
    /// <summary>The CURI0003 text for a <c>stackalloc</c> that no statement prelude declared a storage for.</summary>
    public const string OutsideStatement = "stackalloc outside a statement";

    /// <summary>The CURI0003 text for a spread element (<c>[.. values]</c>), whose length is not a constant.</summary>
    public const string SpreadElement = "spread element in a collection expression";

    /// <summary>
    /// Whether <paramref name="node"/> is a <c>stackalloc</c>, or a collection expression converted to a span, an array
    /// or a <c>[CollectionBuilder]</c> type (whose builder takes the elements as a span), that is not the initializer
    /// of a stack array local declaration; or an array creation that the state machine assigns to the field of its
    /// frame that a local was moved into (<see cref="IsContextFieldValue"/>).
    /// </summary>
    public static bool NeedsStorage(SyntaxNode node, SemanticModel model)
    {
        switch (node)
        {
            case StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax:
                return !IsStackArrayDeclarationInitializer(node, model);
            case ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax:
                return IsContextFieldValue((ExpressionSyntax)node);
            case CollectionExpressionSyntax:
                var target = CollectionExpressionTargets.Classify(ConvertedType(node, model));
                return !IsStackArrayDeclarationInitializer(node, model) &&
                       target is { Kind: CollectionExpressionTargetKind.Storage or CollectionExpressionTargetKind.Builder, IsNullable: false };
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether <paramref name="node"/> is the value of <c>__curius_ctx-&gt;name = &lt;value&gt;</c>: the state machine
    /// moves a local that lives across a split point into its frame, and its initializer becomes that assignment, which
    /// is no longer a declaration that writes a stack array.
    /// </summary>
    public static bool IsContextFieldValue(ExpressionSyntax node) =>
        node.Parent is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment &&
        assignment.Right == node &&
        ContextLocalRewriter.IsContextPointerAccess(assignment.Left);

    /// <summary>
    /// The element type, constant length and initializer of <paramref name="node"/>; when it cannot be a stack array, the
    /// node and the CURI0003 text to report (a size that is not a constant, a spread element, a zero-length array, more
    /// than one dimension).
    /// </summary>
    public static bool TryClassify(SyntaxNode node, SemanticModel model, out StackAllocation allocation,
        out SyntaxNode problemNode, out string problem)
    {
        allocation = default;
        problemNode = node;
        problem = node.Kind().ToString();

        var target = node is ArrayCreationExpressionSyntax creation
            ? model.GetTypeSymbol(creation.Type) ?? ConvertedType(node, model)
            : ConvertedType(node, model);
        if (target is IArrayTypeSymbol { Rank: > 1 })
        {
            problem = GpuCodeConstraints.MultidimensionalArray;
            return false;
        }

        // A collection expression of a [CollectionBuilder] type is the span that its builder takes
        var builder = node is CollectionExpressionSyntax ? CollectionBuilderMethod.Find(target) : null;
        var storageType = builder is { Parameters: [var span] } ? span.Type : target;
        if (GetElementType(node, storageType, model) is not { } elementType ||
            !TryReadElements(node, model, out var length, out var elements, out problemNode, out problem))
        {
            return false;
        }

        // A C# array of length zero is not null, which the Curius null representation cannot tell apart (Z5); an empty
        // span or a null pointer is what C# gives for the others
        if (length == 0 && target is IArrayTypeSymbol)
        {
            problem = GpuCodeConstraints.ZeroLengthArray;
            return false;
        }

        allocation = new StackAllocation(elementType, length, elements, target is IPointerTypeSymbol, builder);
        return true;
    }

    // The element type of the storage: the declared one of a stackalloc, the pointed-at type of a pointer, the element
    // of a span or an array
    private static ITypeSymbol? GetElementType(SyntaxNode node, ITypeSymbol? storageType, SemanticModel model) =>
        node is StackAllocArrayCreationExpressionSyntax { Type: ArrayTypeSyntax arrayType }
            ? model.GetTypeSymbol(arrayType.ElementType)
            : storageType is IPointerTypeSymbol pointer
                ? pointer.PointedAtType
                : InitializationSyntaxExtractor.TryGetArrayElementType(storageType, out var element, out _)
                    ? element
                    : null;

    // The constant length and the initializer of the node; false with the node and the CURI0003 text to report for a
    // size that is not a constant or a spread element
    private static bool TryReadElements(SyntaxNode node, SemanticModel model, out int length,
        out SyntaxNode? elements, out SyntaxNode problemNode, out string problem)
    {
        length = 0;
        elements = null;
        problemNode = node;
        problem = node.Kind().ToString();
        switch (node)
        {
            case StackAllocArrayCreationExpressionSyntax { Initializer: { } initializer }:
                elements = initializer;
                length = initializer.Expressions.Count;
                return true;
            case StackAllocArrayCreationExpressionSyntax
            {
                Type: ArrayTypeSyntax { RankSpecifiers: [{ Sizes: [var size] }, ..] }
            }:
                if (model.GetSafeConstantValue(size) is not { HasValue: true, Value: int constant })
                {
                    problemNode = size;
                    problem = GpuCodeConstraints.DynamicArraySize;
                    return false;
                }

                length = constant;
                return true;
            case ImplicitStackAllocArrayCreationExpressionSyntax implicitStackAlloc:
                elements = implicitStackAlloc.Initializer;
                length = implicitStackAlloc.Initializer.Expressions.Count;
                return true;
            case ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax:
                return TryReadArrayCreation((ExpressionSyntax)node, model, out length, out elements, out problemNode,
                    out problem);
            case CollectionExpressionSyntax collection:
                if (collection.Elements
                    .AsStackEnumerable()
                    .TryFirst(static e => e is not ExpressionElementSyntax, out var spread))
                {
                    problemNode = spread;
                    problem = SpreadElement;
                    return false;
                }

                elements = collection;
                length = collection.Elements.Count;
                return true;
            default:
                return false;
        }
    }

    // new T[N], new T[] { ... }, new[] { ... }: the elements of the initializer, or the constant size
    private static bool TryReadArrayCreation(ExpressionSyntax node, SemanticModel model, out int length,
        out SyntaxNode? elements, out SyntaxNode problemNode, out string problem)
    {
        length = 0;
        problemNode = node;
        problem = node.Kind().ToString();
        if (!InitializationSyntaxExtractor.TryGetArrayInitialization(node, out var count, out var size, out elements))
        {
            return false;
        }

        if (elements != null && count.HasValue)
        {
            length = count.Value;
            return true;
        }

        if (size is null || model.GetSafeConstantValue(size) is not { HasValue: true, Value: int constant })
        {
            problemNode = size ?? node;
            problem = GpuCodeConstraints.DynamicArraySize;
            return false;
        }

        length = constant;
        return true;
    }

    // The declaration path writes T name[N] for this initializer
    private static bool IsStackArrayDeclarationInitializer(SyntaxNode node, SemanticModel model) =>
        node.Parent is EqualsValueClauseSyntax
        {
            Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax } declaration }
        } &&
        InitializationSyntaxExtractor.TryGetArrayElementType(model.GetTypeSymbol(declaration.Type), out _, out _);

    private static ITypeSymbol? ConvertedType(SyntaxNode node, SemanticModel model) =>
        CollectionExpressionTargets.ConvertedType(node, model);
}
