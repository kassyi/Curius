namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether a call of a function may turn a pointer into an integer or back, so that an address passed in one form may
/// come out in the other (<see cref="HeldAddress"/>).
/// </summary>
internal static class PointerIntegerConversions
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_converts = new();

    /// <summary>
    /// Whether the body of <paramref name="method"/>, or of a function it calls, converts between a pointer and an
    /// integer.
    /// </summary>
    /// <remarks>
    /// A function without a body in the compilation answers <see langword="false"/>.
    /// [WHY] Nothing shows what it does, and the answer <see langword="true"/> would report every imported function
    /// that reads a buffer on the stack and returns a <c>long</c>, which is correct code.
    /// </remarks>
    public static bool Reaches(IMethodSymbol method, Compilation compilation)
    {
        var definition = DeviceFunctionEffects.GetDefinition(method);
        var cache = s_converts.For(compilation);
        return cache.TryGetValue(definition, out var cached)
            ? cached
            : cache.GetOrAdd(definition,
                Reaches(definition, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default)));
    }

    // Only the answer for the function that was asked is cached: an answer found inside a call cycle may be incomplete
    private static bool Reaches(IMethodSymbol definition, Compilation compilation, HashSet<IMethodSymbol> visited)
    {
        if (!visited.Add(definition) || !DeviceFunctionBodies.TryGet(definition, compilation, out var bodies))
        {
            return false;
        }

        foreach (var body in bodies)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in body.DescendantNodesAndSelf())
            {
                switch (node)
                {
                    case CastExpressionSyntax cast when IsConversion(cast, model):
                    case InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax when
                        model.GetSymbol(node) is IMethodSymbol callee &&
                        Reaches(DeviceFunctionEffects.GetDefinition(callee), compilation, visited):
                        return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="cast"/> converts between a pointer and an integer that holds an address.</summary>
    public static bool IsConversion(CastExpressionSyntax cast, SemanticModel model)
    {
        var from = model.GetTypeInfo(cast.Expression).Type;
        var to = model.GetTypeInfo(cast).Type;
        return (from is IPointerTypeSymbol && HeldAddressTypes.IsAddressInteger(to)) ||
               (to is IPointerTypeSymbol && HeldAddressTypes.IsAddressInteger(from));
    }
}
