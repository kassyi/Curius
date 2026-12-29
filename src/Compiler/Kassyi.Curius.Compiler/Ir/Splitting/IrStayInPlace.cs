using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Ir.Classifying;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Transpiler.Helpers;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Ir.Splitting;

/// <summary>
/// Whether an operand that C# evaluates before a split can be read where it stands, after the split, instead of
/// being evaluated into a temporary before it.
/// </summary>
/// <remarks>
/// [WHY] Only what no one can change across the split stays: a constant, a default value (<c>default(T?)</c>, which
/// reads and writes nothing, <c>default(Span&lt;T&gt;)</c> included), or a local or by-value parameter that has
/// no other name (<see cref="AliasedVariables"/>), which no other thread and no callee can reach, and that nothing
/// evaluated between it and its use writes. A span or other ref struct, which no temporary keeps across a split, stays
/// unless something after it writes it. The same rule as <c>SpilledArguments.CanStayInPlace</c> (the arguments of a
/// call that splits) and <c>SpilledArguments.IsSpilledLeftOperand</c> (a left operand), applied to every operand.
/// </remarks>
internal static class IrStayInPlace
{
    /// <summary>
    /// Whether <paramref name="operand"/> stays in place.
    /// </summary>
    /// <param name="operand">The operand, evaluated for its value.</param>
    /// <param name="others">What the operands that could change it read and write.</param>
    /// <param name="later">What the operands evaluated after it read and write (a ref struct stays unless these write
    /// it).</param>
    /// <param name="compilation">The compilation.</param>
    public static bool Stays(IrExpression operand, in ExpressionEffects others, in ExpressionEffects later,
        Compilation compilation)
    {
        var value = WithoutBuiltInImplicitConversions(operand);
        if (operand.ConstantValue.HasValue || value.ConstantValue.HasValue || value is IrDefaultValue)
        {
            return true;
        }

        if (value is not IrVariableReference { Variable: var variable } reference)
        {
            return false;
        }

        var read = IrEffects.Of(reference, compilation);
        return variable.IsRefLike
            ? !read.InterferesWith(later)
            : IrEffectWalker.IsUnaliased(variable, compilation) && !read.InterferesWith(others);
    }

    /// <summary>
    /// Whether the index of a target, read once before the split, can be read after it instead: it stays in place
    /// (<see cref="Stays"/>), or it is built without a user-defined or checked operator and without division or
    /// remainder (which can throw) from operands that stay and from values that read nothing (<c>ThreadIndex.X</c>).
    /// A conversion stays only when it cannot throw: an identity, numeric (unchecked), implicit constant or enum
    /// conversion; reading a <see cref="Nullable{T}"/>, unboxing and a reference conversion can.
    /// </summary>
    public static bool StaysAsIndex(IrExpression index, in ExpressionEffects others, in ExpressionEffects later,
        Compilation compilation)
    {
        if (Stays(index, others, later, compilation))
        {
            return true;
        }

        return WithoutBuiltInImplicitConversions(index) switch
        {
            IrBinary { Operator: { Method: null, IsChecked: false } @operator } binary =>
                @operator.Kind is not (BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder) &&
                StaysAsIndex(binary.Left, others, later, compilation) &&
                StaysAsIndex(binary.Right, others, later, compilation),
            IrUnary { Operator: { Method: null, IsChecked: false } } unary =>
                StaysAsIndex(unary.Operand, others, later, compilation),
            IrConversion { Conversion: { Method: null, IsChecked: false, Kind: var kind } } conversion
                when CannotThrow(kind) =>
                StaysAsIndex(conversion.Operand, others, later, compilation),
            IrPropertyReference { Receiver: null, Arguments.IsEmpty: true } property =>
                IrEffects.Of(property, compilation).IsEmpty,
            _ => false
        };
    }

    // The conversions that cannot throw when they are built in and unchecked
    private static bool CannotThrow(IrConversionKind kind) =>
        kind is IrConversionKind.Identity or IrConversionKind.Numeric or IrConversionKind.ImplicitConstant
            or IrConversionKind.Enumeration;

    /// <summary>What evaluating <paramref name="operand"/> as its holder uses it reads and writes.</summary>
    public static ExpressionEffects EffectsOf(IrExpression operand, Compilation compilation) => operand.Category switch
    {
        IrCategory.Location => IrEffects.OfWrittenLocation(operand, compilation),
        IrCategory.ReadOnlyLocation => IrEffects.OfLocation(operand, compilation, readsValue: true),
        _ => IrEffects.Of(operand, compilation)
    };

    /// <summary>
    /// <paramref name="expression"/> without the conversions that C# inserted and that can run at any time
    /// (<see cref="IsInsertedWithoutEffect"/>).
    /// </summary>
    public static IrExpression WithoutBuiltInImplicitConversions(IrExpression expression)
    {
        while (expression is IrConversion conversion && IsInsertedWithoutEffect(conversion))
        {
            expression = conversion.Operand;
        }

        return expression;
    }

    /// <summary>
    /// Whether C# inserted <paramref name="conversion"/> and it runs no user code, reads nothing besides its operand
    /// and cannot throw, so that it gives the same result before and after a split.
    /// </summary>
    /// <remarks>
    /// [WHY] Not every inserted conversion is one C# has implicitly: a cast of a whole tuple literal inserts explicit
    /// conversions of its elements. <c>checked(((byte, byte))(i, j))</c> throws when <c>i</c> does not fit, and
    /// <c>((int, int))(m, j)</c> throws when the <c>int?</c> <c>m</c> has no value.
    /// </remarks>
    public static bool IsInsertedWithoutEffect(IrConversion conversion) =>
        conversion is { IsImplicit: true, Conversion.Method: null } &&
        (conversion.ExistsImplicitly ||
         // The elements of a tuple literal are converted one by one, so nothing is left to convert around the literal
         conversion.Operand is IrTuple ||
         (!conversion.Conversion.IsChecked &&
          (CannotThrow(conversion.Conversion.Kind) ||
           // Only reading the value of a T? can throw; (byte?)i and (byte?)n cannot
           (conversion.Conversion.Kind == IrConversionKind.Nullable &&
            !ExpressionTraps.UnwrapsNullable(conversion.Operand.Type, conversion.Type)))));

    /// <summary>
    /// The value to keep in a temporary for <paramref name="operand"/>: the operand, or what an inserted conversion
    /// without an implicit form converts. No syntax writes such a conversion, so <c>var t = &lt;syntax&gt;;</c> gives
    /// the type of what is converted, and the conversion runs where the temporary is read.
    /// </summary>
    public static IrExpression ValueToKeep(IrExpression operand)
    {
        var value = operand;
        for (var inner = operand;
             inner is IrConversion conversion && IsInsertedWithoutEffect(conversion);
             inner = conversion.Operand)
        {
            if (!conversion.ExistsImplicitly)
            {
                value = conversion.Operand;
            }
        }

        return value;
    }

    /// <summary>
    /// Whether <paramref name="receiver"/> is a local declared as a stack array, which is a location.
    /// </summary>
    public static bool IsStackArray(IrExpression receiver) =>
        WithoutBuiltInImplicitConversions(receiver) is IrVariableReference { Variable.Symbol: ILocalSymbol local } &&
        StackArrayLocals.IsStackArray(local, out _);
}
