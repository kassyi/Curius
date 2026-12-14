namespace Kassyi.Curius.Compiler.Transpiler.Rules.InvocationRules;

/// <summary>
/// Writes <c>string.IsNullOrEmpty(s)</c> of a device string (a constant, <c>null</c>, a string parameter, or a
/// <c>?:</c> or <c>??</c> of those) as <c>__curius_string_is_null_or_empty(&lt;value&gt;)</c>; an argument the device
/// cannot make is CURI0002.
/// </summary>
internal sealed class StringIsNullOrEmptyTranspilerRule : IInvocationTranspilerRule
{
    /// <summary>Whether <paramref name="symbol"/> is <c>string.IsNullOrEmpty(string)</c>.</summary>
    public static bool Claims(IMethodSymbol symbol) => InvocationRuleClaims.ClaimsStringIsNullOrEmpty(symbol);

    /// <inheritdoc />
    public bool TryTranspile(InvocationExpressionSyntax node, ref TranspileContext context, IMethodSymbol symbol)
    {
        if (!Claims(symbol) || node.ArgumentList.Arguments is not [var argument])
        {
            return false;
        }

        DeviceStringEmitter.AppendIsNullOrEmpty(argument.Expression, ref context);
        return true;
    }
}
