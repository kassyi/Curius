using Kassyi.Curius.Compiler.Analysis.Checks;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>What IntegerSemantics decides a binary operator from.</summary>
/// <param name="Kind">The operator.</param>
/// <param name="Type">The type of the result (the operator type; an enum stays the enum).</param>
/// <param name="LeftType">The type of the left operand after its implicit conversion.</param>
/// <param name="IsBuiltIn">No user-defined operator and not lifted.</param>
/// <param name="HasConstantValue">The result is a constant (written as its value).</param>
/// <param name="Left">The range of the left operand; null where the decision does not read it.</param>
/// <param name="Right">The range of the right operand; null where the decision does not read it.</param>
/// <param name="IsChecked">The operator runs in a checked context (<see cref="IntegerOperationFacts.IsChecked(IBinaryOperation)"/>).</param>
internal readonly record struct IntegerBinaryFacts(
    BinaryOperatorKind Kind,
    ITypeSymbol? Type,
    ITypeSymbol? LeftType,
    bool IsBuiltIn,
    bool HasConstantValue,
    IntegerRange? Left,
    IntegerRange? Right,
    bool IsChecked = false)
{
    /// <summary>The facts of operation, the syntax path.</summary>
    public static IntegerBinaryFacts Of(IBinaryOperation operation) =>
        new(
            operation.OperatorKind,
            operation.Type,
            operation.LeftOperand.Type,
            operation.OperatorMethod == null && !operation.IsLifted,
            operation.ConstantValue.HasValue,
            IntegerOperationFacts.ReadsRanges(operation.OperatorKind)
                ? OperationRanges.Of(operation.LeftOperand)
                : null,
            IntegerOperationFacts.ReadsRanges(operation.OperatorKind)
                ? OperationRanges.Of(operation.RightOperand)
                : null,
            IntegerOperationFacts.IsChecked(operation));
}

/// <summary>What IntegerSemantics decides a unary operator from.</summary>
/// <param name="Kind">The operator.</param>
/// <param name="Type">The type of the result.</param>
/// <param name="IsBuiltIn">No user-defined operator and not lifted.</param>
/// <param name="HasConstantValue">The result is a constant.</param>
/// <param name="Operand">The range of the operand; null where the decision does not read it.</param>
/// <param name="IsChecked">The operator runs in a checked context.</param>
internal readonly record struct IntegerUnaryFacts(
    UnaryOperatorKind Kind,
    ITypeSymbol? Type,
    bool IsBuiltIn,
    bool HasConstantValue,
    IntegerRange? Operand,
    bool IsChecked = false)
{
    /// <summary>The facts of operation, the syntax path.</summary>
    public static IntegerUnaryFacts Of(IUnaryOperation operation) =>
        new(
            operation.OperatorKind,
            operation.Type,
            operation.OperatorMethod == null && !operation.IsLifted,
            operation.ConstantValue.HasValue,
            operation.OperatorKind == UnaryOperatorKind.Minus ? OperationRanges.Of(operation.Operand) : null,
            operation.IsChecked);
}

/// <summary>What IntegerSemantics decides an increment or decrement from.</summary>
/// <param name="IsIncrement">++ (false for --).</param>
/// <param name="Type">The type of the operation (IIncrementOrDecrementOperation.Type).</param>
/// <param name="TargetType">The type of the target.</param>
/// <param name="IsBuiltIn">No user-defined operator and not lifted.</param>
/// <param name="IsChecked">The step, and the narrowing of its result to a narrower target, run in a checked context.</param>
internal readonly record struct IntegerStepFacts(
    bool IsIncrement,
    ITypeSymbol? Type,
    ITypeSymbol? TargetType,
    bool IsBuiltIn,
    bool IsChecked = false)
{
    /// <summary>The facts of operation, the syntax path.</summary>
    public static IntegerStepFacts Of(IIncrementOrDecrementOperation operation) =>
        new(
            operation.Kind == OperationKind.Increment,
            operation.Type,
            operation.Target.Type,
            operation.OperatorMethod == null && !operation.IsLifted,
            operation.IsChecked);
}

/// <summary>What IntegerSemantics decides a compound assignment from.</summary>
/// <param name="Kind">The operator.</param>
/// <param name="TargetType">The type of the target.</param>
/// <param name="ValueType">The type of the value.</param>
/// <param name="IsBuiltIn">No user-defined operator and not lifted.</param>
/// <param name="Target">The range of the target; null where the decision does not read it.</param>
/// <param name="Value">The range of the value; null where the decision does not read it.</param>
/// <param name="IsChecked">
/// The operator, and the narrowing of its result to a narrower target, run in a checked context
/// (<see cref="IntegerOperationFacts.IsChecked(ICompoundAssignmentOperation)"/>).
/// </param>
internal readonly record struct IntegerCompoundFacts(
    BinaryOperatorKind Kind,
    ITypeSymbol? TargetType,
    ITypeSymbol? ValueType,
    bool IsBuiltIn,
    IntegerRange? Target,
    IntegerRange? Value,
    bool IsChecked = false)
{
    /// <summary>The facts of operation, the syntax path.</summary>
    public static IntegerCompoundFacts Of(ICompoundAssignmentOperation operation)
    {
        var readsRanges = operation.OperatorKind is BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder;
        return new(
            operation.OperatorKind,
            operation.Target.Type,
            operation.Value.Type,
            operation.OperatorMethod == null && !operation.IsLifted,
            readsRanges ? OperationRanges.Of(operation.Target) : null,
            readsRanges ? OperationRanges.Of(operation.Value) : null,
            IntegerOperationFacts.IsChecked(operation));
    }
}

internal static class IntegerOperationFacts
{
    /// <summary>
    /// Whether the binary operator runs in a checked context: Roslyn marks <c>+ - * /</c>, and the integer remainder,
    /// which throws for <c>MinValue % -1</c> in C#, is added from the lexical context (<see cref="OverflowContext"/>).
    /// </summary>
    public static bool IsChecked(IBinaryOperation operation) =>
        operation.IsChecked ||
        (operation.OperatorKind == BinaryOperatorKind.Remainder && IsSignedWord(operation.Type) &&
         InCheckedContext(operation));

    /// <summary>
    /// Whether the compound assignment runs in a checked context: Roslyn marks <c>+= -= *= /=</c>; the remainder, and
    /// a shift whose result is narrowed to a target narrower than <see langword="int"/>
    /// (<c>byte b; b &lt;&lt;= 1</c> throws in C#), are added from the lexical context.
    /// </summary>
    public static bool IsChecked(ICompoundAssignmentOperation operation) =>
        operation.IsChecked ||
        (operation.OperatorKind switch
        {
            BinaryOperatorKind.Remainder =>
                IntegerSemantics.GetCompoundOperatorType(operation.OperatorKind,
                        operation.Target.Type?.UnwrapNullable(), operation.Value.Type?.UnwrapNullable()) is
                    SpecialType.System_Int32 or SpecialType.System_Int64,
            BinaryOperatorKind.LeftShift or BinaryOperatorKind.UnsignedRightShift =>
                IsNarrowingShift(operation.OperatorKind, operation.Target.Type?.UnwrapNullable()),
            _ => false
        } && InCheckedContext(operation));

    /// <summary>
    /// Whether the explicit conversion runs in a checked context: Roslyn marks the numeric conversions, not the ones
    /// to or from an enum or a nullable, which throw as the numeric ones do.
    /// </summary>
    public static bool IsChecked(IConversionOperation operation) =>
        operation.IsChecked ||
        (!operation.IsImplicit && operation.OperatorMethod is null &&
         (InvolvesEnumOrNullable(operation.Operand.Type) || InvolvesEnumOrNullable(operation.Type)) &&
         InCheckedContext(operation));

    private static bool InCheckedContext(IOperation operation) =>
        operation.SemanticModel is { } model && OverflowContext.IsChecked(model, operation.Syntax);

    // int or long (nint, nuint and the unsigned types cannot divide the minimum of their type by -1)
    private static bool IsSignedWord(ITypeSymbol? type) =>
        IntegerSemantics.Canonical(type?.UnwrapNullable().SpecialType ?? SpecialType.None) is
            SpecialType.System_Int32 or SpecialType.System_Int64;

    /// <summary>
    /// Whether a compound assignment of the operator <paramref name="kind"/> narrows its result into
    /// <paramref name="targetType"/>, narrower than <see langword="int"/>, in a way that throws in a checked context:
    /// <c>byte b; b &lt;&lt;= 1</c> computes in int and the cast back to byte tests the value.
    /// </summary>
    public static bool IsNarrowingShift(BinaryOperatorKind kind, ITypeSymbol? targetType) =>
        kind is BinaryOperatorKind.LeftShift or BinaryOperatorKind.UnsignedRightShift &&
        IntegerSemantics.UnderlyingOrSelf(targetType)?.SpecialType is SpecialType.System_SByte or
            SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char;

    private static bool InvolvesEnumOrNullable(ITypeSymbol? type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Enum } or
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    /// <summary>Whether a binary operator reads the ranges of its operands.</summary>
    public static bool ReadsRanges(BinaryOperatorKind kind) =>
        kind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply or
            BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder;
}
