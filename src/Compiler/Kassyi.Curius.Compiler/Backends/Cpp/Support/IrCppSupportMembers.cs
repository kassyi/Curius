using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Cpp.Support;

/// <summary>
/// The rows of the C++ writer for what is read through a receiver: an element of an array, the <c>Length</c> of an
/// array and a field of a struct. Every other form of these nodes is left to the syntax route.
/// </summary>
internal static class IrCppSupportMembers
{
    /// <summary>
    /// Whether <paramref name="node"/> is an element, a field or the <c>Length</c> of an array and, when it is,
    /// whether the C++ writer spells it on <paramref name="profile"/>. Any other property is not answered here.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, CppBodyProfile profile, out IrSupport support)
    {
        switch (node)
        {
            case IrElementReference element:
                support = OfElement(element, profile);
                return true;
            case IrFieldReference field:
                support = OfField(field, profile);
                return true;
            case IrPropertyReference property:
                return TryOfProperty(property, out support);
            default:
                support = default;
                return false;
        }
    }

    /// <summary>
    /// Whether <paramref name="property"/> is the <c>Length</c> of a one-dimensional array read as a member of the
    /// array, checked or not: the only property the writer spells.
    /// </summary>
    internal static bool IsArrayLength(IrPropertyReference property) =>
        property is
        {
            Property: { Name: "Length", ContainingType.SpecialType: SpecialType.System_Array },
            Receiver.Type: IArrayTypeSymbol { Rank: 1 },
            Arguments.IsEmpty: true
        } &&
        property.Decided.Form == IrMemberForm.ArrayMember;

    private static IrSupport OfElement(IrElementReference element, CppBodyProfile profile)
    {
        if (element.Receiver.Type is not IArrayTypeSymbol { Rank: 1 })
        {
            return IrSupport.Unspelled("NotVector");
        }

        // The syntax route writes a[^1] and a[1..] through helpers of their own (a range needs an error code of its
        // own); the predicate is the one the decision of the element uses
        if (ArrayNullCheck.IsIndexOrRangeType(element.Index.Type))
        {
            return IrSupport.Unspelled("IndexOrRange");
        }

        // The index of an element of a stack array is checked against its length (__curius_element_index)
        if (IrNonNullProof.IsStackArrayReference(element.Receiver))
        {
            return IrSupport.Unspelled("StackArray");
        }

        if (IrCppSupportTypes.UnspellableShape(element.Type, profile) is { } shape)
        {
            return IrCppSupportTypes.Unspelled(shape);
        }

        var decided = element.Decided;
        return decided.Check switch
        {
            IrElementCheck.None when decided.Site is null =>
                IrSupport.Spelled(decided.IndexNeedsOverflowCheck ? "U64Index" : "None"),
            IrElementCheck.NullChecked when decided.Site is not null =>
                IrSupport.Spelled(decided.IndexNeedsOverflowCheck ? "NullCheckedU64Index" : "NullChecked"),
            _ => IrSupport.Unspelled(IrSupportShapes.Describe(element))
        };
    }

    private static IrSupport OfField(IrFieldReference reference, CppBodyProfile profile)
    {
        var field = reference.Field;
        if (field.IsStatic)
        {
            return IrSupport.Unspelled("Static");
        }

        if (field.RefKind != RefKind.None)
        {
            return IrSupport.Unspelled("RefField");
        }

        if (field.IsImplicitlyDeclared)
        {
            return IrSupport.Unspelled("ImplicitField");
        }

        if (field.ContainingType.IsTupleType)
        {
            return IrSupport.Unspelled("TupleElement");
        }

        // The syntax route writes the mapped expression and drops the receiver
        if (profile.Dialect.TryMapIntrinsic(field, out _))
        {
            return IrSupport.Unspelled("DialectIntrinsic");
        }

        if (!field.ContainingType.IsValueType)
        {
            return IrSupport.Unspelled("ClassField");
        }

        if (reference.Receiver is IrInitializedObject)
        {
            return IrSupport.Unspelled("InitializerTarget");
        }

        // The syntax route reads a field at an unaligned offset of a packed struct through a copy; every field of a
        // packed or explicit struct stays there
        StructLayoutReader.Read(field.ContainingType, out var kind, out var pack, out _);
        if (pack > 0 || kind == TypeLayoutKind.Explicit)
        {
            return IrSupport.Unspelled("PackedLayout");
        }

        if (IrCppSupportTypes.UnspellableShape(field.Type, profile) is { } shape)
        {
            return IrCppSupportTypes.Unspelled(shape);
        }

        return reference.Receiver is null ? IrSupport.Unspelled("NoReceiver") : IrSupport.Spelled("Field");
    }

    // Only the Length of an array is answered; every other property keeps the shape of its decision
    private static bool TryOfProperty(IrPropertyReference property, out IrSupport support)
    {
        if (!IsArrayLength(property))
        {
            support = default;
            return false;
        }

        support = IrSupport.Spelled(property.Decided.ReceiverSite is null ? "ArrayLength" : "CheckedArrayLength");
        return true;
    }
}
