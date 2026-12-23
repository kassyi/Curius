namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>Which addresses a value of a type can hold (<see cref="HeldAddress"/>).</summary>
internal static class HeldAddressTypes
{
    // [WHY] A generic struct whose field is a larger construction of the struct has no last type. It is an error of the
    // user's code, but an analyzer meets it while it is typed
    private const int MaxStructs = 256;

    /// <summary>
    /// The address forms that a value of <paramref name="type"/> has room for: a pointer, an integer as wide as one,
    /// and what the fields of a struct and the elements of an array or a span have room for. A type that is not known
    /// (<see langword="null"/>) and a type parameter have room for both.
    /// </summary>
    public static HeldAddress Of(ITypeSymbol? type) => Of(type, null);

    // `structs` holds the structs that were read: reading one again, also inside itself, adds nothing
    private static HeldAddress Of(ITypeSymbol? type, HashSet<ITypeSymbol>? structs) => type switch
    {
        null or ITypeParameterSymbol => HeldAddress.Block,
        IPointerTypeSymbol => HeldAddress.BlockPointer,
        IArrayTypeSymbol array => Of(array.ElementType, structs),
        { SpecialType: SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_Int64
            or SpecialType.System_UInt64 } => HeldAddress.BlockInteger,
        INamedTypeSymbol { EnumUnderlyingType: { } underlying } => Of(underlying, structs),
        INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None or SpecialType.System_Nullable_T }
            named => OfStruct(named, structs ?? new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)),
        _ => HeldAddress.None
    };

    /// <summary>Whether <paramref name="type"/> is an integer that has room for an address.</summary>
    public static bool IsAddressInteger(ITypeSymbol? type) =>
        type is INamedTypeSymbol { SpecialType: not SpecialType.None } or { TypeKind: TypeKind.Enum } &&
        Of(type) == HeldAddress.BlockInteger;

    // [WHY] A span is a pointer to its elements. Its own fields are not read: a reference assembly does not show them
    private static HeldAddress OfStruct(INamedTypeSymbol type, HashSet<ITypeSymbol> structs)
    {
        if (!structs.Add(type))
        {
            return HeldAddress.None;
        }

        if (structs.Count > MaxStructs)
        {
            return HeldAddress.Block;
        }

        var held = type.IsRefLikeType ? HeldAddress.BlockPointer : HeldAddress.None;
        if (type.IsRefLikeType || type.IsTupleType || type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            foreach (var argument in type.TypeArguments)
            {
                held |= Of(argument, structs);
            }
        }

        foreach (var member in type.GetMembers())
        {
            if (held == HeldAddress.Block)
            {
                break;
            }

            if (member is IFieldSymbol { IsStatic: false } field)
            {
                held |= field.IsFixedSizeBuffer && field.Type is IPointerTypeSymbol buffer
                    ? Of(buffer.PointedAtType, structs)
                    : Of(field.Type, structs);
            }
        }

        return held;
    }
}
