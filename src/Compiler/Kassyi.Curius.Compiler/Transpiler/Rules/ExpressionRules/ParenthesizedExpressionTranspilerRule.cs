namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles parenthesized expressions (<c>(expr)</c>) into target dialect parenthesized syntax.
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class ParenthesizedExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<ParenthesizedExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="ParenthesizedExpressionTranspilerRule"/>.
    /// </summary>
    public ParenthesizedExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(ParenthesizedExpressionSyntax node, ref TranspileContext context) =>
        AppendParenthesized(node.Expression, ref context);

    /// <summary>Writes <paramref name="operand"/> in parentheses.</summary>
    internal static void AppendParenthesized(ExpressionSyntax operand, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(operand);
        }
    }
}
