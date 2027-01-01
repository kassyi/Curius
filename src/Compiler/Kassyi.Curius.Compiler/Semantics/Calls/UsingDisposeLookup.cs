namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Looks up the <c>Dispose</c> method that a C# <c>using</c> calls on a resource struct.
/// </summary>
internal static class UsingDisposeLookup
{
    /// <summary>Whether a <c>using</c> of the struct that declares <paramref name="method"/> calls it.</summary>
    public static bool IsDispose(IMethodSymbol method, Compilation compilation) =>
        method.ContainingType is { TypeKind: TypeKind.Struct } type && method.Parameters.Length == 0 &&
        SymbolEqualityComparer.Default.Equals(Find(type, compilation), method);

    /// <summary>
    /// The method that a <c>using</c> of <paramref name="type"/> calls: the implementation of
    /// <see cref="IDisposable.Dispose"/>, or for a <c>ref struct</c> a public parameterless <c>void Dispose()</c>.
    /// </summary>
    public static IMethodSymbol? Find(INamedTypeSymbol type, Compilation compilation)
    {
        // [WHY] C# looks for the pattern first on a ref struct, also when it implements the interface explicitly
        if (type.IsRefLikeType)
        {
            var pattern = type.GetMembers(nameof(IDisposable.Dispose))
                .AsStackEnumerable()
                .OfType<IMethodSymbol>()
                .Where(static method => method is
                {
                    IsStatic: false,
                    ReturnsVoid: true,
                    IsGenericMethod: false,
                    DeclaredAccessibility: not Accessibility.Private
                } && method.Parameters.AsStackEnumerable().All(static p => p.IsOptional || p.IsParams));
            if (pattern.FirstOrDefault(static method => method.Parameters.Length == 0) is { } dispose)
            {
                return dispose;
            }

            // C# calls it with the default values, which is not written: no other method stands for it
            if (pattern.Any())
            {
                return null;
            }
        }

        var interfaceMethod = compilation.GetSpecialType(SpecialType.System_IDisposable)
            .GetMembers(nameof(IDisposable.Dispose))
            .AsStackEnumerable()
            .OfType<IMethodSymbol>()
            .FirstOrDefault(static method => method.Parameters.Length == 0);
        return interfaceMethod != null
            ? type.FindImplementationForInterfaceMember(interfaceMethod) as IMethodSymbol
            : null;
    }
}
