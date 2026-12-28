using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Managed.Support;

/// <summary>The rows of the managed writer for the operators, the conditional and the conversions.</summary>
internal static class IrManagedSupportOperators
{
    /// <summary>
    /// Whether <paramref name="node"/> is an operator, a conditional or a conversion and, when it is, whether the
    /// managed writer spells it as the syntax route writes it; the operands are counted on their own.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, ManagedBodyProfile profile, out IrSupport support)
    {
        IrSupport? row = node switch
        {
            IrBinary or IrUnary or IrLogical or IrConditional or IrConversion => Of((IrExpression)node),
            _ => null
        };
        support = row.GetValueOrDefault();
        return row.HasValue;
    }

    private static IrSupport Of(IrExpression expression)
    {
        // The syntax route keeps e!; dropping it could add nullable warnings to the generated file
        if (expression.SpellingHasNullForgiving)
        {
            return IrSupport.Unspelled("NullForgiving");
        }

        if (expression.Category == IrCategory.Location)
        {
            return IrSupport.Unspelled("Location");
        }

        return expression switch
        {
            IrBinary binary => OfBinary(binary),
            IrUnary { Operator.Method: not null } => IrSupport.Unspelled("UserDefined"),
            IrUnary unary => IrManagedOperatorKinds.Of(unary.Operator.Kind) == SyntaxKind.None
                ? IrSupport.Unspelled("NoOperator")
                : IrSupport.Spelled("Unary"),
            IrLogical => IrSupport.Spelled("Logical"),
            IrConditional { IsRef: true } => IrSupport.Unspelled("RefConditional"),
            IrConditional => IrSupport.Spelled("Conditional"),
            IrConversion conversion => OfConversion(conversion),
            _ => throw new InvalidOperationException("The caller passes an operator, a conditional or a conversion.")
        };
    }

    private static IrSupport OfBinary(IrBinary binary)
    {
        // The syntax route may run a user-defined operator as a rewritten copy: it is a call
        if (binary.Operator.Method is not null)
        {
            return IrSupport.Unspelled("UserDefined");
        }

        if (binary.Decided.ManagedDivision is { } division)
        {
            return division.Form == ManagedDivisionForm.Call
                ? IrSupport.Spelled("ManagedDivision")
                : IrSupport.Unspelled("DivisionForm");
        }

        return IrManagedOperatorKinds.Of(binary.Operator.Kind) == SyntaxKind.None
            ? IrSupport.Unspelled("NoOperator")
            : IrSupport.Spelled("Binary");
    }

    private static IrSupport OfConversion(IrConversion conversion)
    {
        if (conversion.Conversion.Method is not null)
        {
            return IrSupport.Unspelled("UserDefined");
        }

        if (conversion.IsImplicit)
        {
            return IrSupport.Spelled("Implicit");
        }

        // Two conversions of one cast: the syntax has one cast to write
        return conversion.Operand is IrConversion { IsImplicit: false } inner &&
               inner.Source.Span == conversion.Source.Span
            ? IrSupport.Unspelled("SharedCast")
            : IrSupport.Spelled("Cast");
    }
}
