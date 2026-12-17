namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The type-key scope of a creation or a <c>with</c> expression in managed execution (#543): its constructor and the
/// properties and indexers that its initializer writes run inside the expression, which is wrapped as a whole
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
        if (creation is BaseObjectCreationExpressionSyntax &&
            model.GetSymbol(creation) is IMethodSymbol constructor &&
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
