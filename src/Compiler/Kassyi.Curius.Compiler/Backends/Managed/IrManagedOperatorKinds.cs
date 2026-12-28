using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>
/// The C# syntax kind of the operators of the IR, which hold the kind of an operator, not its token. The tables are
/// closed: a kind that C# has no operator for, or that is not listed, has no syntax kind.
/// </summary>
internal static class IrManagedOperatorKinds
{
    /// <summary>The binary expression of <paramref name="kind"/>, or <see cref="SyntaxKind.None"/>.</summary>
    public static SyntaxKind Of(BinaryOperatorKind kind) => kind switch
    {
        BinaryOperatorKind.Add => SyntaxKind.AddExpression,
        BinaryOperatorKind.Subtract => SyntaxKind.SubtractExpression,
        BinaryOperatorKind.Multiply => SyntaxKind.MultiplyExpression,
        BinaryOperatorKind.Divide => SyntaxKind.DivideExpression,
        BinaryOperatorKind.Remainder => SyntaxKind.ModuloExpression,
        BinaryOperatorKind.LeftShift => SyntaxKind.LeftShiftExpression,
        BinaryOperatorKind.RightShift => SyntaxKind.RightShiftExpression,
        BinaryOperatorKind.UnsignedRightShift => SyntaxKind.UnsignedRightShiftExpression,
        BinaryOperatorKind.And => SyntaxKind.BitwiseAndExpression,
        BinaryOperatorKind.Or => SyntaxKind.BitwiseOrExpression,
        BinaryOperatorKind.ExclusiveOr => SyntaxKind.ExclusiveOrExpression,
        BinaryOperatorKind.Equals => SyntaxKind.EqualsExpression,
        BinaryOperatorKind.NotEquals => SyntaxKind.NotEqualsExpression,
        BinaryOperatorKind.LessThan => SyntaxKind.LessThanExpression,
        BinaryOperatorKind.LessThanOrEqual => SyntaxKind.LessThanOrEqualExpression,
        BinaryOperatorKind.GreaterThan => SyntaxKind.GreaterThanExpression,
        BinaryOperatorKind.GreaterThanOrEqual => SyntaxKind.GreaterThanOrEqualExpression,
        _ => SyntaxKind.None
    };

    /// <summary>The prefix expression of <paramref name="kind"/>, or <see cref="SyntaxKind.None"/>.</summary>
    public static SyntaxKind Of(UnaryOperatorKind kind) => kind switch
    {
        UnaryOperatorKind.Plus => SyntaxKind.UnaryPlusExpression,
        UnaryOperatorKind.Minus => SyntaxKind.UnaryMinusExpression,
        UnaryOperatorKind.BitwiseNegation => SyntaxKind.BitwiseNotExpression,
        UnaryOperatorKind.Not => SyntaxKind.LogicalNotExpression,
        _ => SyntaxKind.None
    };
}
