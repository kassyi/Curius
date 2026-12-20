using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The arithmetic in a checked context that no Prelude function tests yet (#2265): integer operations on a
/// <c>Nullable&lt;T&gt;</c> and pointer arithmetic. Writing them as the wrapping C++ operator would be a result C# does
/// not give, so they are reported as CURI0003 until their checks exist (<see cref="GpuCodeConstraints"/>).
/// </summary>
internal static class CheckedArithmetic
{
    /// <summary>
    /// The CURI0003 text for the operation, or <see langword="null"/> when it is not one of those forms or does not run
    /// in a checked context (<see cref="OverflowContext"/>).
    /// </summary>
    public static string? GetUnsupportedReason(IOperation? operation)
    {
        var form = operation switch
        {
            IBinaryOperation { OperatorMethod: null } binary when IsArithmetic(binary.OperatorKind) =>
                Classify(binary.IsLifted, binary.Type, binary.LeftOperand.Type, binary.RightOperand.Type),
            IUnaryOperation { OperatorMethod: null, OperatorKind: UnaryOperatorKind.Minus } unary =>
                Classify(unary.IsLifted, unary.Type),
            IIncrementOrDecrementOperation { OperatorMethod: null } step =>
                Classify(step.IsLifted, step.Target.Type),
            ICompoundAssignmentOperation { OperatorMethod: null } compound when
                IsArithmetic(compound.OperatorKind) || IsNarrowingShift(compound) =>
                Classify(compound.IsLifted, compound.Target.Type),
            _ => Form.None
        };
        if (form == Form.None || operation?.SemanticModel is not { } model ||
            !OverflowContext.IsChecked(model, operation.Syntax))
        {
            return null;
        }

        return form == Form.Nullable ? GpuCodeConstraints.CheckedNullableArithmetic : GpuCodeConstraints.CheckedPointerArithmetic;
    }

    private enum Form
    {
        None,
        Nullable,
        Pointer
    }

    private static Form Classify(bool isLifted, params ITypeSymbol?[] types)
    {
        foreach (var type in types)
        {
            if (type is IPointerTypeSymbol)
            {
                return Form.Pointer;
            }
        }

        if (!isLifted)
        {
            return Form.None;
        }

        // A lifted operator on a floating-point type or bool has no overflow
        return types[0]?.UnwrapNullable() is { } underlying && IsIntegral(underlying) ? Form.Nullable : Form.None;
    }

    private static bool IsIntegral(ITypeSymbol type) =>
        (type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying} ? underlying : type)
        .SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or
            SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or
            SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Char or
            SpecialType.System_IntPtr or SpecialType.System_UIntPtr;

    private static bool IsArithmetic(BinaryOperatorKind kind) =>
        kind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply or
            BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder;

    // A shift narrowed into a target narrower than int throws in a checked context (byte b; b <<= 1)
    private static bool IsNarrowingShift(ICompoundAssignmentOperation compound) =>
        compound.OperatorKind is BinaryOperatorKind.LeftShift or BinaryOperatorKind.UnsignedRightShift &&
        compound.Target.Type?.UnwrapNullable() is { } target &&
        (target is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } ? underlying : target)
        .SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or
            SpecialType.System_UInt16 or SpecialType.System_Char;
}
