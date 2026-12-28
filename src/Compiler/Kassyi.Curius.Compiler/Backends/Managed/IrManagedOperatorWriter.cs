using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>
/// Spells the operators, the conditional and the conversions as the source wrote them: C# gives the copy the same
/// promotions and implicit conversions again. Only an integer division that may divide the minimum by -1 is written as
/// a call of the managed context (<see cref="Semantics.ManagedDivision"/>). It reads no decision made for C++.
/// </summary>
internal static class IrManagedOperatorWriter
{
    /// <summary><c>&lt;left&gt; &lt;operator&gt; &lt;right&gt;</c>, or the call of the division helper.</summary>
    /// <exception cref="InvalidOperationException">The operator is one the writer does not spell.</exception>
    public static ExpressionSyntax Write(IrBinary binary, in IrManagedContext context)
    {
        var left = IrManagedExpressionWriter.Write(binary.Left, in context);
        var right = IrManagedExpressionWriter.Write(binary.Right, in context);
        if (binary.Decided.ManagedDivision is { } division)
        {
            // global::Kassyi.Curius.Core.ManagedGpuContext.<helper>(<left>, <right>)
            return division.Form == ManagedDivisionForm.Call
                ? SyntaxFactory.InvocationExpression(
                    ManagedNames.CreateMemberAccess(division.Helper),
                    SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(
                        [SyntaxFactory.Argument(left), SyntaxFactory.Argument(right)]))
                )
                : throw new InvalidOperationException($"A binary division has no form {division.Form}.");
        }

        var kind = IrManagedOperatorKinds.Of(binary.Operator.Kind);
        return kind != SyntaxKind.None
            ? SyntaxFactory.BinaryExpression(kind, left, right)
            : throw new InvalidOperationException($"C# has no binary operator {binary.Operator.Kind}.");
    }

    /// <summary><c>&lt;operator&gt;&lt;operand&gt;</c>.</summary>
    /// <exception cref="InvalidOperationException">The operator is one the writer does not spell.</exception>
    public static ExpressionSyntax Write(IrUnary unary, in IrManagedContext context)
    {
        var kind = IrManagedOperatorKinds.Of(unary.Operator.Kind);
        return kind != SyntaxKind.None
            ? SyntaxFactory.PrefixUnaryExpression(kind, IrManagedExpressionWriter.Write(unary.Operand, in context))
            : throw new InvalidOperationException($"C# has no prefix operator {unary.Operator.Kind}.");
    }

    /// <summary><c>&lt;left&gt; &amp;&amp; &lt;right&gt;</c> or <c>&lt;left&gt; || &lt;right&gt;</c>.</summary>
    public static ExpressionSyntax Write(IrLogical logical, in IrManagedContext context) =>
        SyntaxFactory.BinaryExpression(
            logical.IsAnd ? SyntaxKind.LogicalAndExpression : SyntaxKind.LogicalOrExpression,
            IrManagedExpressionWriter.Write(logical.Left, in context),
            IrManagedExpressionWriter.Write(logical.Right, in context)
        );

    /// <summary><c>&lt;condition&gt; ? &lt;when true&gt; : &lt;when false&gt;</c>.</summary>
    public static ExpressionSyntax Write(IrConditional conditional, in IrManagedContext context) =>
        SyntaxFactory.ConditionalExpression(
            IrManagedExpressionWriter.Write(conditional.Condition, in context),
            IrManagedExpressionWriter.Write(conditional.WhenTrue, in context),
            IrManagedExpressionWriter.Write(conditional.WhenFalse, in context)
        );

    /// <summary>
    /// <c>(&lt;type&gt;)&lt;operand&gt;</c>, or the operand alone for a conversion that C# inserted, which it inserts
    /// again.
    /// </summary>
    public static ExpressionSyntax Write(IrConversion conversion, in IrManagedContext context)
    {
        var operand = IrManagedExpressionWriter.Write(conversion.Operand, in context);
        return conversion.IsImplicit
            ? operand
            : SyntaxFactory.CastExpression(conversion.Type.ToCsharpTypeSyntax(), operand);
    }
}
