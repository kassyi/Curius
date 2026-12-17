namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The identifier that stands for the <c>Value</c> of the copy of a <c>Nullable&lt;S&gt;</c> receiver while the
/// transpiler writes a null-conditional access (<c>q?.Inner.M()</c>).
/// </summary>
internal static class ConditionalReceiverValue
{
    /// <summary>
    /// Whether <paramref name="expression"/> is the identifier: a value that no other expression names and that has no
    /// symbol, type or operation in the semantic model.
    /// </summary>
    public static bool Is(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax
        {
            Identifier.ValueText: CuriusInternalNames.Lowering.ConditionalReceiverValue
        };
}
