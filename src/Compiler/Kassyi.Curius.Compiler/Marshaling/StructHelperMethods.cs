namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>The helper methods that <c>AotContexts</c> declares for one struct, next to its shadow.</summary>
[Flags]
internal enum StructHelpers
{
    /// <summary>
    /// <c>Marshal_{key}</c> and <c>Unmarshal_{key}</c>, which every struct gets, and <c>AliasLayout_{key}</c>, which it gets
    /// when a launcher may convert overlapping arguments (<see cref="StructHostSource.WithLayouts"/>).
    /// </summary>
    Conversion = 1,

    /// <summary><c>UnmarshalArrays_{key}</c> and <c>AliasHeldArrays_{key}</c>: the struct holds arrays or views.</summary>
    HeldArrays = 2,

    /// <summary><c>CopyArrays_{key}</c>: as <see cref="HeldArrays"/>, on the CPU only.</summary>
    CopyArrays = 4,

    /// <summary>
    /// <c>HoldsArray_{key}</c>: as <see cref="CopyArrays"/>, for a struct whose arrays are compared by identity (not a
    /// <c>Nullable</c> of an array-like type).
    /// </summary>
    HoldsArray = 8
}

/// <summary>
/// Decides which helper methods a struct gets in a dialect. The emitter writes them by this decision
/// (<see cref="StructMarshalingEmitter"/>, <see cref="NullableShadowPlan"/>), and <see cref="AotShadowNames"/> counts
/// the same ones when it looks for a shadow that would take the name of a helper.
/// </summary>
internal static class StructHelperMethods
{
    /// <summary>The helpers of <paramref name="structType"/>, a user struct or a <c>Nullable</c> with a shadow.</summary>
    public static StructHelpers Of(INamedTypeSymbol structType, ITranspilerDialect dialect)
    {
        var isNullable = HostShadowStructs.TryGetNullableValue(structType, out var value);
        var holdsArrays = isNullable
            ? StructArrayHelperEmitter.HoldsArrays(value)
            : TransferClassifier.TryFindArrayField(structType, out _);
        if (!holdsArrays)
        {
            return StructHelpers.Conversion;
        }

        var helpers = StructHelpers.Conversion | StructHelpers.HeldArrays;
        if (!dialect.IsCuda)
        {
            helpers |= StructHelpers.CopyArrays;
            if (!isNullable || !value.IsArrayLikeType())
            {
                helpers |= StructHelpers.HoldsArray;
            }
        }

        return helpers;
    }

    /// <summary>Whether <paramref name="helpers"/> has <paramref name="helper"/>.</summary>
    public static bool Has(this StructHelpers helpers, StructHelpers helper) => (helpers & helper) != 0;

    /// <summary>The names of the helpers that <see cref="Of"/> gives.</summary>
    public static ImmutableArray<string> GetNames(INamedTypeSymbol structType, ITranspilerDialect dialect,
        AotShadowNames names)
    {
        var helpers = Of(structType, dialect);
        var methods = ImmutableArray.CreateBuilder<string>();
        methods.Add(AotHostNames.GetMarshalMethodName(structType, names));
        methods.Add(AotHostNames.GetUnmarshalMethodName(structType, names));
        methods.Add(AotHostNames.GetAliasLayoutMethodName(structType, names));
        if (helpers.Has(StructHelpers.HeldArrays))
        {
            methods.Add(AotHostNames.GetUnmarshalArraysMethodName(structType, names));
            methods.Add(AotHostNames.GetAliasHeldArraysMethodName(structType, names));
        }

        if (helpers.Has(StructHelpers.CopyArrays))
        {
            methods.Add(AotHostNames.GetCopyArraysMethodName(structType, names));
        }

        if (helpers.Has(StructHelpers.HoldsArray))
        {
            methods.Add(AotHostNames.GetHoldsArrayMethodName(structType, names));
        }

        return methods.ToImmutable();
    }
}
