namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// The calls of the unaligned form (<see cref="UnalignedForms"/>) of a getter or a setter of a struct: a free function
/// that takes the receiver as a <c>__curius_unaligned_ref&lt;T&gt;</c>, for a receiver that lies at an offset the
/// alignment of the struct does not divide. The accessor itself is a C++ member function, which reads its struct with
/// the alignment of the struct (CUDA error 716).
/// </summary>
/// <remarks>
/// <para>
/// In a CUDA body, a location that may be unaligned is touched in three ways only: a field is selected from it, its
/// address is passed on as a <c>__curius_unaligned_ref&lt;T&gt;</c> or a <c>void*</c>, or its value is copied by its
/// bytes. It is never read as a <c>T</c>, and no member function is called on it.
/// </para>
/// <para>
/// So a receiver that can be copied (<see cref="UnalignedReceiver"/>) is, and needs no form. This is for the rest: a
/// property of <c>this</c> in the unaligned form of a member, written with or without <c>this</c>, and a receiver whose
/// copy could be told apart from it.
/// </para>
/// </remarks>
internal static class UnalignedAccessors
{
    /// <summary>
    /// Whether a call of <paramref name="accessor"/> on <paramref name="receiver"/> (<see langword="null"/> for a
    /// <c>this</c> that is not written) needs the unaligned form of the accessor.
    /// </summary>
    public static bool IsNeeded(ExpressionSyntax? receiver, IMethodSymbol? accessor, ref TranspileContext context) =>
        context.Emitter.CallsUnalignedForms &&
        accessor is { IsStatic: false, RefKind: RefKind.None, ContainingType.IsGenericType: false } &&
        UnalignedForms.IsUnaligned(receiver, ref context) &&
        HasForm(accessor, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Whether the getter of the property that <paramref name="name"/> reads without <c>this</c> needs its unaligned form.
    /// </summary>
    public static bool IsGetterNeeded(IdentifierNameSyntax name, ISymbol? symbol, ref TranspileContext context) =>
        symbol is IPropertySymbol property &&
        !PropertyAccessorCall.IsAssignmentTarget(name) &&
        PropertyAccessorCall.IsGetter(property, context.Emitter.Dialect) &&
        IsMemberOfReceiver(name, property, ref context) &&
        IsNeeded(null, property.GetMethod, ref context);

    /// <summary>
    /// Whether an assignment to <paramref name="target"/> calls an accessor whose unaligned form is needed: the property,
    /// and the receiver (<see langword="null"/> for a <c>this</c> that is not written).
    /// </summary>
    public static bool IsTargetNeeded(ExpressionSyntax target, ref TranspileContext context,
        [NotNullWhen(true)] out IPropertySymbol? property, out ExpressionSyntax? receiver)
    {
        receiver = null;
        property = null;
        if (!context.Emitter.CallsUnalignedForms ||
            PropertyAccessorCall.GetTargetProperty(target, context.Query.SemanticModel) is not { } named ||
            !PropertyAccessorCall.IsSetter(named, context.Emitter.Dialect))
        {
            return false;
        }

        switch (target.UnwrapParentheses())
        {
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                receiver = access.Expression;
                break;
            case IdentifierNameSyntax name when IsMemberOfReceiver(name, named, ref context):
                break;
            default:
                return false;
        }

        if (!IsNeeded(receiver, named.SetMethod, ref context))
        {
            return false;
        }

        property = named;
        return true;
    }

    /// <summary>
    /// Writes the call of the unaligned form of <paramref name="accessor"/> up to its receiver:
    /// <c>&lt;form&gt;(&amp;&lt;receiver&gt;</c>. The caller writes the other arguments, each after a comma, and the
    /// closing parenthesis.
    /// </summary>
    public static void BeginCall(ExpressionSyntax? receiver, IMethodSymbol accessor, ref TranspileContext context)
    {
        UnalignedForms.AppendCalledName(accessor, ref context);
        context.Emitter.Writer.Append("(&");
        UnalignedForms.AppendLocation(receiver, ref context);
    }

    private static bool HasForm(IMethodSymbol accessor, Compilation compilation) =>
        accessor.OriginalDefinition.AssociatedSymbol is IPropertySymbol property &&
        StructPropertyPlanner.Plan(property, compilation) is var plan &&
        (accessor.MethodKind == MethodKind.PropertyGet ? plan.Getter : plan.Setter).Body != PropertyAccessorBody.None;

    // Not the name of a member in an object initializer (new In { Sum = 1 }), which belongs to the new object
    private static bool IsMemberOfReceiver(IdentifierNameSyntax name, IPropertySymbol property,
        ref TranspileContext context) =>
        context.Emitter.StructSelf is { Form: SelfForm.ReceiverParameter, Type: { } type } &&
        property.ContainingType.OriginalDefinition.IsEqualTo(type.OriginalDefinition) &&
        name.Parent is not AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax };
}
