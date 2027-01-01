namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Decides whether calls or references to a device function route to its generated managed version
/// (<see cref="ManagedVersionAnalysis"/>).
/// </summary>
internal static class ManagedVersionRouting
{
    /// <summary>
    /// Whether the managed bodies of <paramref name="within"/> call a copy of <paramref name="method"/>: its managed
    /// version, or its initialization copy (<see cref="ManagedVersionAnalysis.HasInitializationCopy"/>) when
    /// <paramref name="within"/> is the type that declares it.
    /// </summary>
    public static bool IsRouted(IMethodSymbol method, Compilation compilation, INamedTypeSymbol? within) =>
        ManagedVersionAnalysis.HasManagedVersion(method, compilation) ||
        (SymbolEqualityComparer.Default.Equals(method.ContainingType, within) &&
         ManagedVersionAnalysis.HasInitializationCopy(method, compilation));

    /// <summary>
    /// Whether <paramref name="symbol"/> is an unreduced device function reference that the managed bodies of
    /// <paramref name="within"/> route to a copy (<see cref="IsRouted"/>).
    /// </summary>
    public static bool IsRoutedReference(IMethodSymbol symbol, Compilation compilation, INamedTypeSymbol? within) =>
        symbol.ReducedFrom is null &&
        symbol.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
        IsRouted(symbol, compilation, within);
}
