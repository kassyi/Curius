namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The type-key scopes that a device function needs and does not enter when a struct member that managed execution does
/// not copy calls it: the call runs the function as the user wrote it, and only the copy opens the scopes
/// (<see cref="ManagedTypeKeyedMembers"/>).
/// </summary>
internal static class TypeKeyedUnscopedCalls
{
    // Ends the walk of a generic function that calls itself with a larger type argument at every turn
    private const int MaxFunctions = 256;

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
        if (visited.Count >= MaxFunctions || !visited.Add(function) ||
            !DeviceFunctionBodies.TryGet(function, compilation, out var bodies))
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
