namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Finds the interceptor that C# calls in place of a call (<c>[InterceptsLocation]</c>, C# 12): C# runs the interceptor,
/// where the transpiler would translate the method that the call names.
/// </summary>
/// <remarks>
/// [WHY] An interceptor that another source generator writes is not in the compilation that Curius sees while it
/// generates, so its body cannot be translated; a call that it replaces in GPU code is an error. Only an invocation can
/// be intercepted.
/// </remarks>
internal static class InterceptedCalls
{
    /// <summary>
    /// Whether C# replaces <paramref name="call"/>, a node of the tree of <paramref name="model"/> or a lowered copy of
    /// one, by an interceptor, and that interceptor. A call whose original node cannot be found is looked up as it is
    /// when it belongs to the compilation (an unknown origin is checked); a call that lowering synthesized is not
    /// intercepted.
    /// </summary>
    public static bool TryGetInterceptor(SemanticModel model, InvocationExpressionSyntax call,
        [NotNullWhen(true)] out IMethodSymbol? interceptor)
    {
        interceptor = null;
        InvocationExpressionSyntax original;
        SemanticModel originalModel;
        if (model.TryGetOriginalNode(call, out var node, out var nodeModel))
        {
            if (node is not InvocationExpressionSyntax invocation)
            {
                return false;
            }

            original = invocation;
            originalModel = nodeModel;
        }
        else
        {
            original = call;
            originalModel = model;
        }

        if (!originalModel.Compilation.ContainsSyntaxTree(original.SyntaxTree))
        {
            return false;
        }

        interceptor = originalModel.GetInterceptorMethod(original);
        return interceptor is not null;
    }
}
