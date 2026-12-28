using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>
/// Hands each IR expression to the writer of its family and puts the parentheses of the source around it; a family
/// adds its case here.
/// </summary>
internal static class IrManagedExpressionWriter
{
    /// <summary><paramref name="expression"/> with as many parentheses around it as the source had.</summary>
    /// <exception cref="InvalidOperationException">The expression is one the writer does not spell.</exception>
    public static ExpressionSyntax Write(IrExpression expression, in IrManagedContext context)
    {
        var written = WriteWithoutParentheses(expression, in context);
        for (var i = 0; i < expression.Parentheses; i++)
        {
            written = SyntaxFactory.ParenthesizedExpression(written);
        }

        return written;
    }

    private static ExpressionSyntax WriteWithoutParentheses(IrExpression expression, in IrManagedContext context) =>
        expression switch
        {
            IrConstant constant => IrManagedLeafWriter.WriteConstant(constant),
            IrVariableReference reference => IrManagedLeafWriter.WriteVariable(reference),
            IrBinary binary => IrManagedOperatorWriter.Write(binary, in context),
            IrUnary unary => IrManagedOperatorWriter.Write(unary, in context),
            IrLogical logical => IrManagedOperatorWriter.Write(logical, in context),
            IrConditional conditional => IrManagedOperatorWriter.Write(conditional, in context),
            IrConversion conversion => IrManagedOperatorWriter.Write(conversion, in context),
            _ => throw new InvalidOperationException(
                $"The writer does not spell the expression at offset {expression.Source.Start}.")
        };
}
