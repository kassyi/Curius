namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The conversion that C# applies to each item of a spread element to give it to the <c>Add</c>: none when the item
/// already has the parameter type, an implicit numeric conversion (<see cref="UserDefined"/> is null), or the
/// user-defined operator <see cref="UserDefined"/>.
/// </summary>
/// <remarks>
/// [WHY] The conversion has no operation of its own, and the writer and every analysis that looks at calls must see the
/// same one, so both classify it here (<see cref="ImplicitAddCall.ItemConversion"/>).
/// </remarks>
/// <param name="Converts">Whether the item is converted to the parameter type before the call.</param>
/// <param name="UserDefined">The user-defined conversion operator; null for none or a numeric conversion.</param>
internal readonly record struct SpreadItemConversion(bool Converts, IMethodSymbol? UserDefined)
{
    /// <summary>The item is passed as it is.</summary>
    public static SpreadItemConversion None => default;

    /// <summary>
    /// How C# converts an item of <paramref name="itemType"/> to <paramref name="parameterType"/>, as it would an
    /// argument: an identity needs nothing, an implicit numeric or a user-defined conversion is written; null for any
    /// other form (a nullable, a reference or a boxing conversion), which has no form in the output.
    /// </summary>
    public static SpreadItemConversion? Classify(ITypeSymbol itemType, ITypeSymbol parameterType,
        Compilation compilation)
    {
        var conversion = compilation.ClassifyCommonConversion(itemType, parameterType);
        if (conversion.IsIdentity)
        {
            return None;
        }

        if (conversion is { Exists: true, IsImplicit: true, IsNumeric: true })
        {
            return new SpreadItemConversion(true, null);
        }

        return conversion is { Exists: true, IsImplicit: true, IsUserDefined: true, MethodSymbol: { } method } &&
               itemType.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T
            ? new SpreadItemConversion(true, method)
            : null;
    }
}
