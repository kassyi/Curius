using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Supplies syntax-transpiler type resolution, struct registration, and lazy diagnostic reporting to
/// <see cref="CppTypeWriter"/>.
/// </summary>
internal readonly struct TranspileTypeServices(
    Reporter reporter,
    SyntaxNode? currentNode,
    INamedTypeSymbol? currentStructType,
    Compilation compilation,
    HashSet<INamedTypeSymbol> usedStructs) : ICppTypeServices
{
    /// <summary>
    /// Returns the emitted C++ name when <paramref name="type"/> is an emitted user struct, or <see langword="null"/>.
    /// </summary>
    internal static string? ResolveUserTypeName(INamedTypeSymbol type) =>
        EmittedUserTypes.IsEmittedUserType(type) ? GlobalCppNames.GetTypeName(type) : null;

    /// <inheritdoc />
    public ITypeSymbol? SubstituteTypeParameters(ITypeSymbol? typeSymbol) =>
        StructTypeSubstitution.SubstituteTypeParameters(typeSymbol, currentStructType, compilation);

    /// <inheritdoc />
    public void RegisterUsedStruct(ITypeSymbol typeSymbol) =>
        StructOrdering.RegisterUsedStructIfApplicable(typeSymbol, currentStructType, compilation, usedStructs, reporter);

    /// <inheritdoc />
    public string? TryGetUserTypeName(INamedTypeSymbol type)
    {
        if (!EmittedUserTypes.IsEmittedUserType(type) || GlobalCppNames.HasTypeName(type))
        {
            return ResolveUserTypeName(type);
        }

        // A type argument that holds a function pointer gives the type no name. The analyzer reports the declared forms
        // where they are written (UnsupportedConstructRule, KernelSignatureRule); this is the one place that every spelling
        // of a type passes, so any other use fails here instead of throwing, and the text goes on to the end of the unit
        // with the failure stated in it
        if (currentNode is not null)
        {
            reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, currentNode, GpuCodeConstraints.FunctionPointerTypeArgument);
        }
        else
        {
            reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, Location.None, GpuCodeConstraints.FunctionPointerTypeArgument);
        }

        return "void";
    }

    /// <inheritdoc />
    public void ReportUnsubstitutedTypeParameter(ITypeParameterSymbol typeParameter)
    {
        if (currentNode is not null)
        {
            reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, currentNode, "unsubstituted type parameter");
            return;
        }

        var location = typeParameter.Locations
            .AsStackEnumerable()
            .FirstOrDefault(static loc => loc.IsInSource) ?? Location.None;
        reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, location, "unsubstituted type parameter");
    }
}
