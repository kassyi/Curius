namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles <c>checked(expr)</c> and <c>unchecked(expr)</c> as the parenthesized operand: the context is not a
/// construct of the output, it decides how the operations inside are written (<see cref="OverflowContext"/>).
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class CheckedExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<CheckedExpressionSyntax>
{
    /// <inheritdoc />
    public override void Transpile(CheckedExpressionSyntax node, ref TranspileContext context) =>
        ParenthesizedExpressionTranspilerRule.AppendParenthesized(node.Expression, ref context);
}
