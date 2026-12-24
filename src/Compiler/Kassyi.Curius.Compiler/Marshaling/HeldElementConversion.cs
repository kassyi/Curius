namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// An element type that a struct argument holds in array-like fields and that a launcher converts: what the launcher
/// needs to convert overlapping holders as a whole when no argument has that element type (<see cref="AliasConversion"/>).
/// </summary>
/// <param name="HostType">The host element type.</param>
/// <param name="ShadowType">
/// The <c>AotContexts</c> shadow of the element. It names the element type: two tuples that differ only in the names of
/// their elements have one shadow.
/// </param>
/// <param name="MarshalMethod">The <c>Marshal_</c> method of the element.</param>
/// <param name="UnmarshalMethod">The <c>Unmarshal_</c> method of the element.</param>
/// <param name="UnmarshalArraysMethod">
/// The <c>UnmarshalArrays_</c> method of an element that holds arrays, otherwise <see langword="null"/>.
/// </param>
/// <param name="IsConvertedOnCuda">Whether the CUDA launcher converts the element.</param>
/// <param name="IsConvertedOnCpu">Whether the CPU launcher converts the element.</param>
/// <param name="Traits">How the argument holds the elements.</param>
internal readonly record struct HeldElementConversion(
    string HostType,
    string ShadowType,
    string MarshalMethod,
    string UnmarshalMethod,
    string? UnmarshalArraysMethod,
    bool IsConvertedOnCuda,
    bool IsConvertedOnCpu,
    HeldElementTraits Traits)
{
    /// <summary>Whether the launcher of <paramref name="dialect"/> converts the element.</summary>
    public bool IsConverted(ITranspilerDialect dialect) => dialect.IsCuda ? IsConvertedOnCuda : IsConvertedOnCpu;

    /// <summary>The converted elements that a parameter of type <paramref name="parameterType"/> holds.</summary>
    public static EquatableArray<HeldElementConversion> Collect(ITypeSymbol parameterType,
        INamedTypeSymbol? kernelClass)
    {
        var elements = HeldElementWalk.Of(parameterType).Elements;
        var conversions = ImmutableArray.CreateBuilder<HeldElementConversion>(elements.Count);
        foreach (var held in elements)
        {
            var element = held.Key;
            conversions.Add(new HeldElementConversion(
                element.GetFullyQualifiedCsharpName(),
                AotHostNames.GetAotStructPath(element, kernelClass),
                AotHostNames.GetQualifiedMarshalMethodName(element, kernelClass),
                AotHostNames.GetQualifiedUnmarshalMethodName(element, kernelClass),
                HoldsArrays(element) ? AotHostNames.GetQualifiedUnmarshalArraysMethodName(element, kernelClass) : null,
                KernelParameterShape.IsConverted(element, HostDialects.Cuda),
                KernelParameterShape.IsConverted(element, HostDialects.Cpu),
                held.Value));
        }

        return conversions.MoveToImmutable().AsEquatableArray();
    }

    private static bool HoldsArrays(ITypeSymbol element) =>
        element is INamedTypeSymbol named &&
        StructHelperMethods.Of(named, HostDialects.Cuda).Has(StructHelpers.HeldArrays);
}
