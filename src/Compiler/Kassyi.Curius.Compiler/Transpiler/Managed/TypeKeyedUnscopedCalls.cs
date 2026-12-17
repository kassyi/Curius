namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The type-key scopes that a device function needs and does not enter when a struct member that managed execution does
/// not copy calls it: the call runs the function as the user wrote it, and only the copy opens the scopes
/// (<see cref="ManagedTypeKeyedMembers"/>).
/// </summary>
internal static class TypeKeyedUnscopedCalls
{
    // Ends the walk of a generic function that calls itself with a larger type argument at every turn; the functions
    // without type arguments are finite, so they do not count
    private const int MaxGenericFunctions = 256;

    /// <summary>
    /// The closed struct whose member <paramref name="function"/>, or a device function that it calls, uses outside the
    /// scope of that struct when it runs as written; <see langword="null"/> when there is none. A use of
    /// <paramref name="openScope"/>, the struct whose scope is open at the call, is inside it.
    /// </summary>
    public static INamedTypeSymbol? FindStruct(IMethodSymbol function, INamedTypeSymbol? openScope,
        Compilation compilation) =>
        FindStruct(function, openScope, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));

    private static INamedTypeSymbol? FindStruct(IMethodSymbol called, INamedTypeSymbol? openScope,
        Compilation compilation, HashSet<IMethodSymbol> visited)
    {
        var function = called.GetConstructedReducedFrom() ?? called;
        // [WHY] Roslyn gives a partial method of a constructed type (G<short>) no PartialImplementationPart, so the
        // definition is asked for the part that has the body
        var withBody = function.OriginalDefinition.PartialImplementationPart ?? function;
        if (!visited.Add(function) || (IsConstructed(function) && CountConstructed(visited) > MaxGenericFunctions) ||
            !DeviceFunctionBodies.TryGet(withBody, compilation, out var bodies))
        {
            return null;
        }

        var typeArguments = TypeArgumentMap.Of(function);
        foreach (var body in bodies)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in body.DescendantNodesAndSelf())
            {
                if (node is ExpressionSyntax expression &&
                    FindStruct(expression, model, typeArguments, openScope, visited) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static bool IsConstructed(IMethodSymbol function) =>
        !SymbolEqualityComparer.Default.Equals(function, function.OriginalDefinition);

    private static int CountConstructed(HashSet<IMethodSymbol> functions)
    {
        var count = 0;
        foreach (var function in functions)
        {
            count += IsConstructed(function) ? 1 : 0;
        }

        return count;
    }

    // A struct member that the function uses is not followed: its own uses are reported where they are written
    private static INamedTypeSymbol? FindStruct(ExpressionSyntax expression, SemanticModel model,
        TypeArgumentMap typeArguments, INamedTypeSymbol? openScope, HashSet<IMethodSymbol> visited)
    {
        if (ManagedTypeKeyedMembers.FindScopeStruct(expression, model) is { } used &&
            typeArguments.Substitute(used) is INamedTypeSymbol closedStruct &&
            !SymbolEqualityComparer.Default.Equals(closedStruct, openScope))
        {
            return closedStruct;
        }

        return expression is SimpleNameSyntax name && model.GetSymbol(name) is IMethodSymbol called &&
               called.HasDeviceFunctionAttribute() && !NameofOperator.Encloses(name, model)
            ? FindStruct(typeArguments.Substitute(called), openScope, model.Compilation, visited)
            : null;
    }
}
