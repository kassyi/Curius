using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Which uses of a by-value parameter may change it, for the parameters that <see cref="LivenessRecorder"/> follows
/// (CURI0039, #965).
/// </summary>
internal static class ParameterChanges
{
    /// <summary>
    /// Whether the use of a parameter (or of its flow capture) may change it: as the target of an assignment or an
    /// increment (also of one of its fields), as a <c>ref</c> or <c>out</c> argument, as the receiver of a method or
    /// property accessor that is not <c>readonly</c>, as an element of a deconstruction, or where a reference to it or its
    /// address is taken. The uses of a local that holds a reference (<paramref name="aliases"/>) decide what it changes. A
    /// write through a <c>ref</c> field changes the variable it refers to, not the parameter; only rebinding the field
    /// (<c>p.F = ref v</c>) does. A plain assignment of the parameter itself is written by the recorder.
    /// </summary>
    // [WHY] A change is an error (CURI0039), and correct code is never rejected on a suspicion: a reference that a callee
    // takes counts only for the parameter and its fields, not for an element of an inline array or a fixed-size buffer
    public static bool MayChange(IOperation reference, ParameterAliases aliases) =>
        Follow(reference, out var use) switch
        {
            VariableUse.Changed => true,
            VariableUse.Taken => IsParameterOrField(use),
            VariableUse.Stored => IsParameterOrField(use) && !aliases.Follows(use),
            _ => false
        };

    /// <summary>
    /// <see cref="VariableUses.Follow"/> with every accessor that is not <c>readonly</c> taken as one that may change the
    /// struct, whose body the caller does not see, and with the slices of a span followed; never
    /// <see cref="VariableUse.Sliced"/>.
    /// </summary>
    public static VariableUse Follow(IOperation reference, out IOperation use)
    {
        while (true)
        {
            var outcome = VariableUses.Follow(reference, static _ => true, out use);
            if (outcome != VariableUse.Sliced || use.Parent is not { } slice)
            {
                return outcome;
            }

            reference = slice;
        }
    }

    /// <summary>
    /// Whether <paramref name="use"/> names a parameter (or its flow capture), a field of it that is a value, or a
    /// <c>ref</c> conditional with one of these in a branch.
    /// </summary>
    public static bool IsParameterOrField(IOperation use) => use switch
    {
        IParameterReferenceOperation or IFlowCaptureReferenceOperation => true,
        IFieldReferenceOperation { Field: { RefKind: RefKind.None, IsFixedSizeBuffer: false }, Instance: { } instance } =>
            IsParameterOrField(instance),
        IConditionalOperation { IsRef: true, WhenFalse: { } whenFalse } conditional =>
            IsParameterOrField(conditional.WhenTrue) || IsParameterOrField(whenFalse),
        _ => false
    };

    /// <summary>
    /// Whether the use of the flow capture of a property of a parameter (<c>p.P</c>, the target that the graph captures
    /// before a conditional value) may change the parameter: through the accessor that the use calls.
    /// </summary>
    public static bool MayChangeThroughCapturedProperty(IFlowCaptureReferenceOperation reference, IPropertySymbol property) =>
        MayChangeThroughAccessors(reference, property);

    /// <summary>
    /// Whether the use of the flow capture of a <c>ref</c> field of a parameter (<c>p.Ref</c>) may change the parameter:
    /// only when the field itself is rebound (<c>p.Ref = ref v</c>), not when a value is written through it (#1004).
    /// </summary>
    public static bool MayChangeCapturedRefField(IFlowCaptureReferenceOperation reference) =>
        reference.Parent is ISimpleAssignmentOperation { IsRef: true } assignment && assignment.Target == reference;

    /// <summary>
    /// The parameter that <paramref name="value"/> is, is a field of (<c>p</c>, <c>p.X</c>, <c>p.X.Y</c>), is a direct
    /// <c>ref</c> field of (<c>p.Ref</c>, <c>p.X.Ref</c>) or is the receiver of <paramref name="property"/> of
    /// (<c>p.P</c>, <c>p.X.P</c>); none for a member accessed through a <c>ref</c> field (<c>p.Ref.Y</c>).
    /// </summary>
    public static IParameterSymbol? RootParameter(
        IOperation value,
        out bool isWhole,
        out bool isRefField,
        out IPropertySymbol? property)
    {
        property = null;
        isRefField = false;
        if (value is IPropertyReferenceOperation { Instance: { } receiver } propertyReference)
        {
            property = propertyReference.Property;
            value = receiver;
        }

        isWhole = property == null;
        while (value is IFieldReferenceOperation { Instance: { } instance } field)
        {
            if (field.Field.RefKind != RefKind.None)
            {
                if (!isWhole)
                {
                    return null;
                }

                isRefField = true;
            }

            value = instance;
            isWhole = false;
        }

        return (value as IParameterReferenceOperation)?.Parameter;
    }

    /// <summary>An element of the left side of a deconstruction, <c>((a, b), c) = &lt;value&gt;</c>.</summary>
    public static bool IsDeconstructionTarget(ITupleOperation tuple)
    {
        IOperation current = tuple;
        while (current.Parent is ITupleOperation outer)
        {
            current = outer;
        }

        return current.Parent is IDeconstructionAssignmentOperation deconstruction && deconstruction.Target == current;
    }

    // use (p.P, or its flow capture) = v calls the setter, use += v and use++ the getter and the setter, any other use the
    // getter; a property that returns a reference has no setter (p.Ref = v writes through the getter's reference)
    private static bool MayChangeThroughAccessors(IOperation use, IPropertySymbol property)
    {
        var (getter, setter) = OperationCalls.GetAccessorUsage(use, property);
        return (getter && property.GetMethod is { } get && MayChangeReceiver(get)) ||
               (setter && property.SetMethod is { } set && MayChangeReceiver(set));
    }

    // A method that may change the struct it is called on
    private static bool MayChangeReceiver(IMethodSymbol method) =>
        !method.IsStatic && !method.IsReadOnly && method.ContainingType is { IsValueType: true, IsReadOnly: false };
}
