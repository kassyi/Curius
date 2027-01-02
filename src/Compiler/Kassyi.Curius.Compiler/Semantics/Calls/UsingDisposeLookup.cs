namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Looks up the <c>Dispose</c> method that a C# <c>using</c> calls on a resource struct.
/// </summary>
internal static class UsingDisposeLookup
{
    /// <summary>Whether a <c>using</c> of the struct that declares <paramref name="method"/> calls it.</summary>
    public static bool IsDispose(IMethodSymbol method, Compilation compilation) =>
        method is { ReturnsVoid: true, ContainingType: { TypeKind: TypeKind.Struct } type } &&
        (method.Parameters.Length == 0 || method.Name == nameof(IDisposable.Dispose)) &&
        SymbolEqualityComparer.Default.Equals(Find(type, compilation), method);

    /// <summary>
    /// The method that a <c>using</c> of <paramref name="type"/> calls: the implementation of
    /// <see cref="IDisposable.Dispose"/>, or for a <c>ref struct</c> the <c>void Dispose</c> that the call
    /// <c>x.Dispose()</c> binds to, whose parameters then have their default values. <see langword="null"/> when there
    /// is none, or when <see cref="HasUnsupportedPattern"/> holds.
    /// </summary>
    public static IMethodSymbol? Find(INamedTypeSymbol type, Compilation compilation)
    {
        // [WHY] C# looks for the pattern first on a ref struct, also when it implements the interface explicitly. A
        // call that is ambiguous, or binds to a method with a result, is not the pattern: C# takes the interface then
        if (type.IsRefLikeType && FindPattern(type, compilation, out var isUnsupported) is { ReturnsVoid: true } pattern)
        {
            return isUnsupported ? null : pattern;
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

    /// <summary>
    /// Whether a <c>using</c> of <paramref name="type"/> calls a <c>Dispose</c> with a <c>params</c> parameter, which
    /// device code does not have (CURI0034), or with a caller-info parameter, whose value differs between the usings
    /// that share the one definition of <c>Dispose</c>.
    /// </summary>
    public static bool HasUnsupportedPattern(INamedTypeSymbol type, Compilation compilation) =>
        type.IsRefLikeType && FindPattern(type, compilation, out var isUnsupported) is { ReturnsVoid: true } &&
        isUnsupported;

    // The method that x.Dispose() binds to: one without parameters, then one whose parameters all have default values,
    // then one that takes an empty params collection. Null when there is none or two are as good
    private static IMethodSymbol? FindPattern(INamedTypeSymbol type, Compilation compilation, out bool isUnsupported)
    {
        isUnsupported = false;
        IMethodSymbol? optional = null;
        IMethodSymbol? expanded = null;
        var isAmbiguous = false;
        foreach (var member in type.GetMembers(nameof(IDisposable.Dispose)))
        {
            if (member is not IMethodSymbol { IsStatic: false, IsGenericMethod: false } method ||
                !IsAccessible(method, compilation) ||
                !method.Parameters.AsStackEnumerable().All(static p => p.IsOptional || p.IsParams))
            {
                continue;
            }

            if (method.Parameters.Length == 0)
            {
                return method;
            }

            if (method.Parameters[method.Parameters.Length - 1].IsParams)
            {
                expanded ??= method;
            }
            else
            {
                isAmbiguous |= optional is not null;
                optional ??= method;
            }
        }

        if (isAmbiguous)
        {
            return null;
        }

        isUnsupported = optional is null
            ? expanded is not null
            : optional.Parameters.AsStackEnumerable().Any(CallerInfoArgument.IsCallerInfoParameter);
        return optional ?? expanded;
    }

    // The type itself is accessible where the using stands. A lowered copy of the compilation has an assembly symbol of
    // its own, so the assemblies are compared by name
    private static bool IsAccessible(IMethodSymbol method, Compilation compilation) =>
        method.DeclaredAccessibility == Accessibility.Public ||
        (method.DeclaredAccessibility == Accessibility.Internal &&
         (method.ContainingAssembly.Name == compilation.Assembly.Name ||
          method.ContainingAssembly.GivesAccessTo(compilation.Assembly)));
}
