using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The type-key scope of a creation, a <c>with</c> or a collection expression in managed execution (#543): its
/// constructor and the properties and indexers that its initializer writes run inside the expression, which is wrapped
/// as a whole
/// (<see cref="ManagedTypeKeyedMembers"/>).
/// </summary>
internal static class TypeKeyedCreations
{
    /// <summary>
    /// The closed struct whose scope <paramref name="creation"/> enters, or <see langword="null"/> when it runs no
    /// member that needs one, or members of two closed structs (<paramref name="other"/>), which no one scope serves.
    /// </summary>
    public static INamedTypeSymbol? FindScopeStruct(ExpressionSyntax creation, SemanticModel model,
        out INamedTypeSymbol? first, out INamedTypeSymbol? other)
    {
        first = null;
        other = null;
        var initializer = creation switch
        {
            BaseObjectCreationExpressionSyntax created => created.Initializer,
            WithExpressionSyntax with => with.Initializer,
            _ => null
        };
        // A collection expression of a struct with Add ([] or [x, y]) creates the struct by the constructor that C#
        // binds for it, which no 'new' names
        var called = creation switch
        {
            BaseObjectCreationExpressionSyntax => model.GetSymbol(creation) as IMethodSymbol,
            CollectionExpressionSyntax collection => GetConstructMethod(collection, model),
            _ => null
        };
        if (called is { } constructor &&
            StructConstructorEmitter.IsEmittedStructConstructor(constructor, model.Compilation) &&
            ManagedTypeKeyedMembers.AsScopeStruct(constructor.ContainingType, model.Compilation) is { } constructed &&
            SharedMemoryReach.MayReach(constructor, model.Compilation))
        {
            first = constructed;
        }

        if (initializer is not null)
        {
            AddInitializerStructs(initializer, model, ref first, ref other);
        }

        return other is null ? first : null;
    }

    private static IMethodSymbol? GetConstructMethod(CollectionExpressionSyntax collection, SemanticModel model) =>
        model.TryGetOriginalNode(collection, out var original, out var originalModel) &&
        originalModel.GetOperation(original) is ICollectionExpressionOperation operation
            ? operation.ConstructMethod
            : null;

    // { Stored = 4, [0] = 5, Inner = { Stored = 6 } }: each target is a member of the created value, or of a field of
    // it
    private static void AddInitializerStructs(InitializerExpressionSyntax initializer, SemanticModel model,
        ref INamedTypeSymbol? first, ref INamedTypeSymbol? other)
    {
        foreach (var expression in initializer.Expressions)
        {
            if (expression is not AssignmentExpressionSyntax assignment)
            {
                continue;
            }

            if (model.GetSymbol(assignment.Left) is IPropertySymbol property &&
                ManagedTypeKeyedMembers.GetScopeStruct(property, model.Compilation) is { } closedStruct)
            {
                ManagedTypeKeyedMembers.AddStruct(closedStruct, ref first, ref other);
            }

            if (assignment.Right is InitializerExpressionSyntax nested)
            {
                AddInitializerStructs(nested, model, ref first, ref other);
            }
        }
    }
}
