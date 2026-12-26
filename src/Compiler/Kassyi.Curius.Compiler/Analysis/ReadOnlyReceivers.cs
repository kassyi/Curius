using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Classifies whether an <see cref="IOperation"/> receiver is a C# readonly variable (C# §12.6.6.1 / §12.8.10.2), so
/// a non-<see langword="readonly"/> struct method or mutating property getter must operate on a defensive copy.
/// </summary>
internal static class ReadOnlyReceivers
{
    /// <summary>
    /// Whether <paramref name="receiver"/> is a variable C# does not let a member write: an <see langword="in"/> or
    /// <see langword="ref readonly"/> parameter, a <see langword="ref readonly"/> local, a <see langword="readonly"/>
    /// field (outside a constructor of its declaring struct on <see langword="this"/>), a value-type field or inline
    /// array element of a readonly variable or of a local C# does not let the body assign
    /// (<see cref="IsUnassignableLocal"/>), <see langword="this"/> inside a <see langword="readonly"/> non-constructor
    /// member, a <see langword="ref readonly"/> call or property result, or a <see langword="ref"/> conditional whose
    /// reachable branch is a readonly variable.
    /// </summary>
    /// <remarks>
    /// A <see langword="foreach"/> or <see langword="using"/> local is not included itself: C# forbids assigning it or
    /// passing it as <see langword="ref"/>, but a method called on it receives the variable itself, not a copy
    /// (<c>using (var e = list.GetEnumerator()) while (e.MoveNext())</c> relies on it). A field of one is a value in C#,
    /// so <c>e.Inner.Bump()</c> runs on a copy. A pattern variable is an ordinary local, and a
    /// <c>foreach (ref readonly ...)</c> variable is a <see langword="ref readonly"/> local.
    /// </remarks>
    public static bool IsReadOnlyVariable(IOperation receiver) =>
        IsReadOnlyVariable(receiver, foldConstantRefCondition: true);

    /// <summary>
    /// Whether <paramref name="local"/> is a <see langword="foreach"/> or <see langword="using"/> variable that holds its
    /// own value: C# does not let the body assign it, so a field of it is not a variable (C# §12.8.7.2) and a member that
    /// is not <see langword="readonly"/> is called on a copy of the field.
    /// </summary>
    public static bool IsUnassignableLocal(ILocalSymbol local) =>
        local.RefKind == RefKind.None && (local.IsForEach || local.IsUsing);

    // Whether a struct field or an inline array element of the variable is readonly
    private static bool HasReadOnlyParts(IOperation variable, bool foldConstantRefCondition) =>
        variable switch
        {
            IParenthesizedOperation parenthesized =>
                HasReadOnlyParts(parenthesized.Operand, foldConstantRefCondition),
            ILocalReferenceOperation local when IsUnassignableLocal(local.Local) => true,
            _ => IsReadOnlyVariable(variable, foldConstantRefCondition)
        };

    private static bool IsReadOnlyVariable(IOperation receiver, bool foldConstantRefCondition) =>
        receiver switch
        {
            IParenthesizedOperation parenthesized => IsReadOnlyVariable(parenthesized.Operand, foldConstantRefCondition),
            IParameterReferenceOperation parameter =>
                parameter.Parameter.RefKind is RefKind.In or RefKind.RefReadOnlyParameter ||
                IsCapturedPrimaryConstructorParameterInReadOnlyMember(parameter),
            ILocalReferenceOperation local => local.Local.RefKind == RefKind.RefReadOnly,
            // `r = ref p` is the variable as r names it: readonly when r is a ref readonly local
            ISimpleAssignmentOperation { IsRef: true } assignment =>
                IsReadOnlyVariable(assignment.Target, foldConstantRefCondition),
            IFieldReferenceOperation { Field.IsReadOnly: true } field =>
                !IsWrittenInConstructor(field),
            IFieldReferenceOperation { Instance: { } instance, Field.ContainingType.IsValueType: true } =>
                HasReadOnlyParts(instance, foldConstantRefCondition),
            // Roslyn binds [InlineArray] indexing on a ref conditional as ref readonly whenever either branch is
            // readonly, even when the condition is constant.
            IInlineArrayAccessOperation inlineArray =>
                HasReadOnlyParts(inlineArray.Instance, foldConstantRefCondition: false),
            IInstanceReferenceOperation self =>
                self.SemanticModel?.GetEnclosingSymbol(self.Syntax.SpanStart) is IMethodSymbol
                {
                    IsReadOnly: true,
                    MethodKind: not MethodKind.Constructor
                },
            IInvocationOperation invocation => invocation.TargetMethod.RefKind == RefKind.RefReadOnly,
            IPropertyReferenceOperation reference => reference.Property.RefKind == RefKind.RefReadOnly,
            IConditionalOperation { IsRef: true } conditional => foldConstantRefCondition
                ? conditional.Condition.ConstantValue switch
                {
                    { HasValue: true, Value: true } => IsReadOnlyVariable(conditional.WhenTrue, foldConstantRefCondition),
                    { HasValue: true, Value: false } =>
                        conditional.WhenFalse is { } falseBranch &&
                        IsReadOnlyVariable(falseBranch, foldConstantRefCondition),
                    _ => IsReadOnlyVariable(conditional.WhenTrue, foldConstantRefCondition) ||
                         (conditional.WhenFalse is { } whenFalse &&
                          IsReadOnlyVariable(whenFalse, foldConstantRefCondition))
                }
                : IsReadOnlyVariable(conditional.WhenTrue, foldConstantRefCondition: false) ||
                  (conditional.WhenFalse is { } branch &&
                   IsReadOnlyVariable(branch, foldConstantRefCondition: false)),
            _ => false
        };

    // A readonly field of the struct, written through this in a constructor of the struct, is not readonly there.
    private static bool IsWrittenInConstructor(IFieldReferenceOperation field) =>
        field.Instance is IInstanceReferenceOperation &&
        field.SemanticModel?.GetEnclosingSymbol(field.Syntax.SpanStart) is IMethodSymbol
        {
            MethodKind: MethodKind.Constructor
        } constructor &&
        constructor.ContainingType.IsEqualTo(field.Field.ContainingType);

    private static bool IsCapturedPrimaryConstructorParameterInReadOnlyMember(IParameterReferenceOperation parameter) =>
        parameter.Parameter.ContainingSymbol is IMethodSymbol ctor &&
        ctor.IsPrimaryConstructor() &&
        parameter.SemanticModel?.GetEnclosingSymbol(parameter.Syntax.SpanStart) is IMethodSymbol
        {
            IsReadOnly: true,
            MethodKind: not MethodKind.Constructor
        };
}
