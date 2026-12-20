using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionInterceptors;

/// <summary>
/// Fails the integer operation on a <c>Nullable&lt;T&gt;</c> or a pointer in a checked context
/// (<see cref="CheckedArithmetic"/>), which no Prelude function tests yet: CURI0003 at the expression, never the
/// wrapping operator.
/// </summary>
internal sealed class CheckedArithmeticInterceptor : IExpressionInterceptor
{
    /// <inheritdoc />
    public bool TryAppend(ExpressionSyntax expression, ref TranspileContext context)
    {
        // The operators the predicate decides on, so that no other expression asks for its operation
        if (expression.Kind() is not (SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or
            SyntaxKind.MultiplyExpression or SyntaxKind.DivideExpression or SyntaxKind.ModuloExpression or
            SyntaxKind.UnaryMinusExpression or SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression or
            SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression or
            SyntaxKind.AddAssignmentExpression or SyntaxKind.SubtractAssignmentExpression or
            SyntaxKind.MultiplyAssignmentExpression or SyntaxKind.DivideAssignmentExpression or
            SyntaxKind.ModuloAssignmentExpression or SyntaxKind.LeftShiftAssignmentExpression or
            SyntaxKind.RightShiftAssignmentExpression or SyntaxKind.UnsignedRightShiftAssignmentExpression))
        {
            return false;
        }

        if (CheckedArithmetic.GetUnsupportedReason(context.Query.SemanticModel.GetSafeOperation(expression)) is not
            { } reason)
        {
            return false;
        }

        context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, expression, reason);
        context.Visitor.AppendUnsupportedPlaceholder(expression);
        return true;
    }
}
