namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The <c>GetPinnableReference</c> that C# calls for <c>fixed (T* p = e)</c> when <c>e</c> is not an address, an array,
/// a string or a span: <c>fixed (int* p = s)</c> pins <c>ref s.GetPinnableReference()</c>, an instance method or else
/// an extension method of the type of <c>s</c>.
/// </summary>
/// <remarks>
/// [WHY] Roslyn 4.8 does not show the call as an operation, so the call is bound as if it were written: C# picks
/// the method as it does for a call without arguments, overload resolution among extension methods included. Curius writes
/// arrays, strings and spans as its own views, which convert to a pointer without the call.
/// </remarks>
internal static class PinnableReferenceLookup
{
    private const string MethodName = "GetPinnableReference";

    /// <summary>
    /// The method that the <c>fixed</c> statement calls for <paramref name="initializer"/>, an extension method in its
    /// reduced form; <see langword="null"/> when it calls none.
    /// </summary>
    public static IMethodSymbol? Find(ExpressionSyntax initializer, SemanticModel model)
    {
        if (initializer is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } ||
            !model.TryGetOriginalNode(initializer, out var original, out var originalModel) ||
            originalModel.GetTypeInfo(original).Type is not
                INamedTypeSymbol { SpecialType: not SpecialType.System_String } type ||
            type.IsSpanOrReadOnlySpan())
        {
            return null;
        }

        // (<initializer>).GetPinnableReference()
        var call = SyntaxFactory.InvocationExpression(SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            SyntaxFactory.ParenthesizedExpression(((ExpressionSyntax)original).WithoutTrivia()),
            SyntaxFactory.IdentifierName(MethodName)));
        return originalModel.GetSpeculativeSymbolInfo(original.SpanStart, call,
                SpeculativeBindingOption.BindAsExpression).Symbol is IMethodSymbol
            {
                Parameters.Length: 0, IsStatic: false
            } method && (method.ReturnsByRef || method.ReturnsByRefReadonly)
            ? method
            : null;
    }
}
