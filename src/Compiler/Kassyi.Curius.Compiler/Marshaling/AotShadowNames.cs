using Kassyi.Curius.Compiler.Transpiler;

namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Tells the native shadow structs of one kernel class apart: a struct keeps its readable name
/// (<see cref="AotHostNames"/>: <c>Pair</c>, <c>Box_Int32</c>) unless another struct of the class, or a helper method of
/// one, has that name in <c>AotContexts</c>, and takes its distinguished name otherwise.
/// </summary>
/// <remarks>
/// The readable name drops namespaces, enclosing classes and a trailing <c>Context</c>, so <c>N1.Pair</c> and
/// <c>N2.Pair</c> share one. The distinguished name is the C++ name of the struct
/// (<see cref="GlobalCppNames.GetTypeName"/>), which encodes the whole C# path, can be written in C# and is translated
/// back by the demangler. [WHY] Every struct of a collision takes it, not only the later one: otherwise adding a kernel
/// parameter could make <c>AotContexts.Pair</c> name another struct without an error. A shadow that has the name of a
/// helper is renamed alone, since a type and a method cannot be mistaken for each other.
/// </remarks>
internal sealed class AotShadowNames
{
    private static readonly ConditionalWeakTable<INamedTypeSymbol, AotShadowNames> s_ofClass = new();

    /// <summary>The names outside a kernel class: every struct has its readable name.</summary>
    public static readonly AotShadowNames Readable = new();

    // The distinguished names themselves, so that two symbols of one struct (tuple element names) are found alike
    private readonly HashSet<string> _distinguished = new(StringComparer.Ordinal);

    private AotShadowNames()
    {
    }

    /// <summary>
    /// The names for the structs of all kernels of <paramref name="kernelClass"/>, whose launchers share one
    /// <c>AotContexts</c>; <see cref="Readable"/> when it is <see langword="null"/>.
    /// </summary>
    public static AotShadowNames Of(INamedTypeSymbol? kernelClass) =>
        kernelClass is null ? Readable : s_ofClass.GetValue(kernelClass, static type => Create(type));

    /// <summary>
    /// Gets the distinguished name of <paramref name="symbol"/> when the struct does not keep its readable one.
    /// </summary>
    public bool TryGetDistinguished(ISymbol symbol, [NotNullWhen(true)] out string? name)
    {
        name = _distinguished.Count > 0 && symbol is INamedTypeSymbol type && GlobalCppNames.HasTypeName(type)
            ? GlobalCppNames.GetTypeName(type)
            : null;
        if (name is not null && _distinguished.Contains(name))
        {
            return true;
        }

        name = null;
        return false;
    }

    /// <summary>
    /// Whether <paramref name="first"/> and <paramref name="second"/> are one struct at run time, which C# converts
    /// into each other by identity: the names of tuple elements do not count (<c>Box&lt;(int A, int B)&gt;</c> is
    /// <c>Box&lt;(int, int)&gt;</c>).
    /// </summary>
    public static bool IsSameStruct(ITypeSymbol first, ITypeSymbol second)
    {
        if (SymbolEqualityComparer.Default.Equals(first, second))
        {
            return true;
        }

        switch (first, second)
        {
            case (IArrayTypeSymbol a, IArrayTypeSymbol b):
                return a.Rank == b.Rank && IsSameStruct(a.ElementType, b.ElementType);
            case (IPointerTypeSymbol a, IPointerTypeSymbol b):
                return IsSameStruct(a.PointedAtType, b.PointedAtType);
            case (INamedTypeSymbol a, INamedTypeSymbol b):
                if (!SymbolEqualityComparer.Default.Equals(a.OriginalDefinition, b.OriginalDefinition) ||
                    (a.ContainingType is { } aContainer && b.ContainingType is { } bContainer &&
                     !IsSameStruct(aContainer, bContainer)))
                {
                    return false;
                }

                for (var i = 0; i < a.TypeArguments.Length; i++)
                {
                    if (!IsSameStruct(a.TypeArguments[i], b.TypeArguments[i]))
                    {
                        return false;
                    }
                }

                return true;
            default:
                return false;
        }
    }

    private static AotShadowNames Create(INamedTypeSymbol kernelClass)
    {
        var structs = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var onCpu = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var member in kernelClass.GetMembers())
        {
            if (member is IMethodSymbol kernel && kernel.HasAttribute(KnownAttributes.GpuKernel))
            {
                structs.UnionWith(StructMarshalingEmitter.CollectStructs(kernel));
                onCpu.UnionWith(StructMarshalingEmitter.CollectCpuStructs(kernel));
            }
        }

        var names = new AotShadowNames();
        if (structs.Count == 0)
        {
            return names;
        }

        // The shadow of a nested struct is declared inside a shadow of each struct around it
        var declared = new HashSet<INamedTypeSymbol>(structs, SymbolEqualityComparer.Default);
        foreach (var type in structs)
        {
            for (var parent = AotHostNames.GetEnclosingCustomStruct(type);
                 parent is not null && declared.Add(parent);
                 parent = AotHostNames.GetEnclosingCustomStruct(parent))
            {
            }
        }

        // [WHY] Once is enough: a distinguished name, the names of its helpers and the paths of the structs inside it
        // hold the whole C# path of a struct, so no other struct or helper has one of them
        names.DistinguishCollisions(declared, structs, onCpu);
        return names;
    }

    private void DistinguishCollisions(HashSet<INamedTypeSymbol> declared, HashSet<INamedTypeSymbol> onCuda,
        HashSet<INamedTypeSymbol> onCpu)
    {
        var helpers = new HashSet<string>(StringComparer.Ordinal);
        AddHelperPaths(onCuda, HostDialects.Cuda, helpers);
        AddHelperPaths(onCpu, HostDialects.Cpu, helpers);

        var owners = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        // Most programs have no collision, so the builder is made when the first one is found
        ImmutableArray<INamedTypeSymbol>.Builder? colliding = null;
        foreach (var type in declared)
        {
            var path = AotHostNames.GetAotStructPath(type, this);
            if (helpers.Contains(path) || IsUnusableName(type))
            {
                colliding ??= ImmutableArray.CreateBuilder<INamedTypeSymbol>();
                colliding.Add(type);
            }

            if (!owners.TryGetValue(path, out var owner))
            {
                owners.Add(path, type);
            }
            else if (!IsSameStruct(owner, type))
            {
                colliding ??= ImmutableArray.CreateBuilder<INamedTypeSymbol>();
                colliding.Add(owner);
                colliding.Add(type);
            }
        }

        if (colliding is null)
        {
            return;
        }

        // Added after the walk, which reads the names
        for (var i = 0; i < colliding.Count; i++)
        {
            var type = colliding[i];
            // A struct without a C++ name has no device code either, which its kernel reports: it keeps its name
            if (GlobalCppNames.HasTypeName(type))
            {
                _distinguished.Add(GlobalCppNames.GetTypeName(type));
            }
        }
    }

    // A struct named Context, whose readable name is empty, and one with the name of the class around the shadows
    private static bool IsUnusableName(INamedTypeSymbol type) =>
        AotHostNames.GetNativeStructName(type, Readable) is "" or AotHostNames.AotContextsClassName;

    // [WHY] Both dialects together, though a shadow may meet a helper in one of them only: the name of a shadow is
    // public, and code that uses it compiles in both
    private void AddHelperPaths(HashSet<INamedTypeSymbol> structs, ITranspilerDialect dialect, HashSet<string> paths)
    {
        foreach (var type in structs)
        {
            foreach (var helper in StructHelperMethods.GetNames(type, dialect, this))
            {
                paths.Add($"{AotHostNames.AotContextsClassName}.{helper}");
            }
        }
    }
}
