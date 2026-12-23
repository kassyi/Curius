using Microsoft.CodeAnalysis;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.StackArrays;

/// <summary>Decides whether a value of a type can refer to a storage.</summary>
/// <remarks>
/// A struct is judged once per definition, not once per constructed type: its fields either always hold a reference, or
/// do so when the arguments of some of its type parameters do. Each definition is walked once, so the cost does not grow
/// with the number of constructed types, and a struct that contains itself (which does not compile) ends the walk.
/// </remarks>
internal sealed class CarrierTypes
{
    private readonly Dictionary<ITypeSymbol, Content> _contents = new(SymbolEqualityComparer.Default);

    /// <summary>What the fields of a struct definition hold.</summary>
    /// <param name="HoldsReference">Whether a field holds a reference for any type arguments.</param>
    /// <param name="Parameters">The type parameters whose values the fields hold.</param>
    private readonly record struct Content(bool HoldsReference, ImmutableArray<ITypeParameterSymbol> Parameters);

    /// <summary>
    /// An array, a span, a pointer, a delegate, or a struct with a ref field or a field of such a type (tuples included)
    /// can refer to a storage.
    /// </summary>
    public bool IsCarrier(ITypeSymbol? type) => IsCarrier(type, parameters: null);

    /// <summary>
    /// Whether a value of <paramref name="type"/> can hold the address of a variable: a pointer, a ref struct, or a struct
    /// with a field of such a type. An array or a delegate refers to a storage, but never to an element or a variable
    /// that a call receives by reference.
    /// </summary>
    public static bool CanHoldAddress(ITypeSymbol type) => CanHoldAddress(type, enclosing: null);

    // A struct that contains itself does not compile, but its walk has to end
    private static bool CanHoldAddress(ITypeSymbol type, HashSet<ISymbol>? enclosing)
    {
        if (type is IPointerTypeSymbol || type.IsRefLikeType)
        {
            return true;
        }

        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } structType)
        {
            return false;
        }

        enclosing ??= new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        if (!enclosing.Add(structType.OriginalDefinition))
        {
            return false;
        }

        foreach (var member in structType.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field && CanHoldAddress(field.Type, enclosing))
            {
                return true;
            }
        }

        enclosing.Remove(structType.OriginalDefinition);
        return false;
    }

    // Adds the type parameters that type holds a value of to parameters: their arguments decide
    private bool IsCarrier(ITypeSymbol? type, ImmutableArray<ITypeParameterSymbol>.Builder? parameters)
    {
        switch (type)
        {
            case null:
                return false;
            case IArrayTypeSymbol or IPointerTypeSymbol:
                return true;
            // A delegate refers to the variables that its lambda captures
            case { TypeKind: TypeKind.Delegate }:
                return true;
            case ITypeParameterSymbol parameter:
                parameters?.Add(parameter);
                return false;
        }

        if (type.IsArrayLikeType())
        {
            return true;
        }

        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct } structType)
        {
            return false;
        }

        var content = ContentOf(structType.OriginalDefinition);
        if (content.HoldsReference)
        {
            return true;
        }

        foreach (var parameter in content.Parameters)
        {
            if (IsCarrier(ArgumentFor(structType, parameter), parameters))
            {
                return true;
            }
        }

        return false;
    }

    private Content ContentOf(INamedTypeSymbol definition)
    {
        if (_contents.TryGetValue(definition, out var known))
        {
            return known;
        }

        // Read again only by a struct that contains itself
        _contents[definition] = new Content(false, ImmutableArray<ITypeParameterSymbol>.Empty);
        var parameters = ImmutableArray.CreateBuilder<ITypeParameterSymbol>();
        var holdsReference = false;
        foreach (var member in definition.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field &&
                (field.RefKind != RefKind.None || IsCarrier(field.Type, parameters)))
            {
                holdsReference = true;
                break;
            }
        }

        var content = new Content(holdsReference, Distinct(parameters));
        _contents[definition] = content;
        return content;
    }

    private static ImmutableArray<ITypeParameterSymbol> Distinct(ImmutableArray<ITypeParameterSymbol>.Builder parameters)
    {
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var distinct = ImmutableArray.CreateBuilder<ITypeParameterSymbol>();
        foreach (var parameter in parameters)
        {
            if (seen.Add(parameter))
            {
                distinct.Add(parameter);
            }
        }

        return distinct.ToImmutable();
    }

    // The argument of a type parameter that type or a type around it declares
    private static ITypeSymbol? ArgumentFor(INamedTypeSymbol type, ITypeParameterSymbol parameter)
    {
        for (var declaring = type; declaring != null; declaring = declaring.ContainingType)
        {
            if (SymbolEqualityComparer.Default.Equals(declaring.OriginalDefinition, parameter.ContainingSymbol))
            {
                return declaring.TypeArguments[parameter.Ordinal];
            }
        }

        return null;
    }
}
