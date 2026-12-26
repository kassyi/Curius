using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Classifies whether an <see cref="IOperation"/> receiver is a C# value (no storage location), so a member that
/// may change its receiver runs on a copy: the C++ expression of a value can still be an lvalue (<c>c ? q : p</c>,
/// <c>(p = q)</c>), where a non-const member function would write the variable.
/// </summary>
internal static class ValueReceivers
{
    /// <summary>
    /// Whether <paramref name="receiver"/> is a value: anything that is not a variable (<see cref="OperationExtensions.IsVariable"/>
    /// lists the variable forms; every other form is a value) and not the copy that a null-conditional access on a
    /// <see cref="Nullable{T}"/> made, which C# lets a call change.
    /// </summary>
    public static bool IsValue(IOperation? receiver) =>
        !receiver.IsVariable() && !IsConditionalNullableValue(receiver);

    // The Value of the copy that a null-conditional access on a Nullable<S> made, or a field chain on it: a local of
    // the lowering, so a call may change it, as C# changes the GetValueOrDefault() copy (Roslyn
    // LocalRewriter_ConditionalAccess)
    private static bool IsConditionalNullableValue(IOperation? operation) =>
        operation switch
        {
            IConditionalAccessInstanceOperation instance => instance.Type is { IsValueType: true },
            IFieldReferenceOperation { Instance: { } instance } => IsConditionalNullableValue(instance),
            _ => false
        };
}
