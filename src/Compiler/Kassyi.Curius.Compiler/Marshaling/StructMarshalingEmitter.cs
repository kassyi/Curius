
namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>Entry point for discovering user structs and generating their host marshaling infrastructure.</summary>
internal static class StructMarshalingEmitter
{
    /// <summary>The runtime type that the CUDA launcher passes to <c>Marshal_</c> as <c>deviceArrays</c>.</summary>
    internal const string DeviceArrayRegionsType = "global::Kassyi.Curius.Runtime.Interop.DeviceArrayRegions";
    internal const string CudaArraysParameter = "deviceArrays";
    internal const string CpuArraysParameter = "allocatedPtrs";
    // The Unmarshal_ parameter that holds the arrays of the launch (ILaunchArrayRegions), from which an array field the
    // kernel assigned is resolved (HeldArrayResolution)
    internal const string LaunchArraysParameter = "launchArrays";

    /// <summary>
    /// The arguments after <c>native</c> of a nested <c>Unmarshal_</c> call: <c>launchArrays, hStream</c> in the
    /// overload that resolves the arrays a kernel assigned (<see cref="HeldArrayGate"/>), <c>hStream</c> in the other.
    /// </summary>
    internal static string UnmarshalTail(bool resolves) => resolves ? $"{LaunchArraysParameter}, hStream" : "hStream";
    internal const string MirroredHostParameter = "hostValue";

    /// <summary>Emits the rendered structs of a kernel class (<see cref="RenderStructs"/>).</summary>
    /// <remarks>A struct whose <c>AotContexts</c> name is already taken gets no helpers; CURI0058 reports it.</remarks>
    internal static void WriteStructMarshaling(SourceWriter writer, EquatableArray<StructHostSource> structs, bool isCuda)
    {
        if (structs.Length > 0)
        {
            using var suppression =
                writer.WarningSuppressed(ManagedPointerWarning.Id, ManagedPointerWarning.Description);
            foreach (var s in structs)
            {
                writer.Append(s.GetText(isCuda));
            }
        }
    }

    /// <summary>
    /// Renders the native shadow struct and the marshaling methods of each custom struct of <paramref name="kernel"/>'s
    /// parameters and return type, one per <c>AotContexts</c> name (<see cref="CollectUniqueStructs"/>).
    /// </summary>
    /// <remarks>
    /// The element of an array has CPU text only when the CPU launcher converts it; an Identical element is passed as
    /// the pinned array.
    /// </remarks>
    internal static EquatableArray<StructHostSource> RenderStructs(IMethodSymbol kernel)
    {
        var cudaStructs = CollectUniqueStructs([kernel], HostDialects.Cuda, null);
        var cpuStructs = CollectUniqueStructs([kernel], HostDialects.Cpu, null);
        var declaredOnCpu = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        CollectCpuStructs(kernel, declaredOnCpu);

        // A shadow can have the name of a helper in one dialect only, where it has no text
        var structTypes = new List<INamedTypeSymbol>(cudaStructs);
        foreach (var s in cpuStructs)
        {
            if (!structTypes.Exists(known =>
                    string.Equals(AotHostNames.GetAotStructPath(known), AotHostNames.GetAotStructPath(s),
                        StringComparison.Ordinal)))
            {
                structTypes.Add(s);
            }
        }

        var sources = ImmutableArray.CreateBuilder<StructHostSource>(structTypes.Count);
        var launcherAssembly = kernel.ContainingAssembly;
        var resolves = HeldArrayGate.Resolves(kernel);
        foreach (var s in structTypes)
        {
            var hasCuda = Contains(cudaStructs, s);
            var hasCpu = Contains(cpuStructs, s) && declaredOnCpu.Contains(s);
            sources.Add(new StructHostSource(
                AotHostNames.GetAotStructPath(s),
                hasCuda ? RenderStructForDialect(s, HostDialects.Cuda, launcherAssembly, resolves) : string.Empty,
                hasCpu ? RenderStructForDialect(s, HostDialects.Cpu, launcherAssembly, resolves) : string.Empty,
                GeneratedMemberAccessibility.OfShadowed(s).ChooseIn(kernel.ContainingType),
                resolves && hasCuda,
                resolves && hasCpu));
        }

        return sources.MoveToImmutable().AsEquatableArray();
    }

    private static bool Contains(ImmutableArray<INamedTypeSymbol> structs, INamedTypeSymbol structType) =>
        structs.Contains(structType, SymbolEqualityComparer.Default);

    // [WHY] The overloads that resolve the arrays a kernel assigned come after the others, which every launch whose
    // kernel cannot show such an assignment to its caller calls as before (HeldArrayGate)
    private static string RenderStructForDialect(INamedTypeSymbol s, ITranspilerDialect dialect,
        IAssemblySymbol launcherAssembly, bool resolves)
    {
        if (HostShadowStructs.TryGetNullableValue(s, out _))
        {
            return NullableShadowEmitter.Render(NullableShadowPlan.Create(s, dialect), dialect, resolves);
        }

        var helpers = StructHelperMethods.Of(s, dialect);
        var structLayout = TypeLayoutCalculator.GetStructLayout(s, dialect);
        using var writer = new SourceWriter();
        NativeStructEmitter.WriteNativeStructDeclaration(writer, s, structLayout, dialect, launcherAssembly);
        StructMarshalMethodEmitter.WriteMarshalMethod(writer, s, structLayout, dialect, launcherAssembly, resolves);
        WriteUnmarshalMethods(writer, s, structLayout, dialect, launcherAssembly, helpers, resolves: false);
        if (resolves)
        {
            WriteUnmarshalMethods(writer, s, structLayout, dialect, launcherAssembly, helpers, resolves: true);
        }

        if (helpers.Has(StructHelpers.HeldArrays))
        {
            StructArrayHelperEmitter.WriteAliasHeldArraysMethod(writer, s, structLayout, dialect, launcherAssembly);
        }

        if (helpers.Has(StructHelpers.CopyArrays))
        {
            StructArrayHelperEmitter.WriteCopyArraysMethod(writer, s, structLayout, launcherAssembly);
        }

        if (helpers.Has(StructHelpers.HoldsArray))
        {
            StructArrayHelperEmitter.WriteHoldsArrayMethods(writer, s, structLayout, launcherAssembly);
        }

        return writer.ToString();
    }

    // Unmarshal_, and UnmarshalArrays_ for a struct that holds arrays
    private static void WriteUnmarshalMethods(SourceWriter writer, INamedTypeSymbol s, StructLayoutInfo structLayout,
        ITranspilerDialect dialect, IAssemblySymbol launcherAssembly, StructHelpers helpers, bool resolves)
    {
        StructUnmarshalMethodEmitter.WriteUnmarshalMethod(writer, s, structLayout, dialect, launcherAssembly, resolves);
        if (helpers.Has(StructHelpers.HeldArrays))
        {
            StructUnmarshalMethodEmitter.WriteUnmarshalArraysMethod(writer, s, structLayout, dialect, launcherAssembly,
                resolves);
        }
    }

    /// <summary>
    /// Collects the custom structs of the kernel signatures, one per <c>AotContexts</c> name. A struct that maps to a
    /// name that another struct already has, or whose shadow directly in <c>AotContexts</c> has the name of a helper
    /// that another struct gets in <paramref name="dialect"/> (<see cref="StructHelperMethods.GetNames"/>), is skipped and,
    /// when <paramref name="duplicates"/> is given, recorded.
    /// </summary>
    /// <remarks>
    /// Two constructions of one generic struct (<c>Box&lt;int&gt;</c>, <c>Box&lt;long&gt;</c>) are not duplicates: the
    /// native declaration is not generic, so each construction has its own layout, and its name carries the type
    /// arguments (<c>Box_Int32</c>, <c>Box_Int64</c>).
    /// </remarks>
    internal static ImmutableArray<INamedTypeSymbol> CollectUniqueStructs(IEnumerable<IMethodSymbol> kernels,
        ITranspilerDialect dialect,
        ImmutableArray<(INamedTypeSymbol Kept, INamedTypeSymbol Duplicate, string Name)>.Builder? duplicates)
    {
        var structTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var declaredOnCpu = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var kernel in kernels)
        {
            kernel.Parameters
                .AsStackEnumerable()
                .Do(structTypes, static (parameter, structs) => CollectParameterStructs(parameter.Type, structs));
            CollectReturnStruct(kernel.ReturnType, HostDialects.Cuda, structTypes);
            CollectReturnStruct(kernel.ReturnType, HostDialects.Cpu, structTypes);
            CollectCpuStructs(kernel, declaredOnCpu);
        }

        var declared = dialect.IsCuda ? structTypes : declaredOnCpu;
        var helperOwners = CollectHelperOwners(declared, dialect);
        var byName = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        var unique = ImmutableArray.CreateBuilder<INamedTypeSymbol>(structTypes.Count);
        foreach (var s in structTypes)
        {
            var name = AotHostNames.GetAotStructPath(s);
            if (declared.Contains(s) &&
                helperOwners.TryGetValue(name, out var owner) && !SymbolEqualityComparer.Default.Equals(owner, s))
            {
                duplicates?.Add((owner, s, name));
            }
            else if (!byName.TryGetValue(name, out var kept))
            {
                byName.Add(name, s);
                unique.Add(s);
            }
            else
            {
                duplicates?.Add((kept, s, name));
            }
        }

        return unique.ToImmutable();
    }

    // [WHY] AotContexts declares the helpers of a struct (Marshal_{key} and the others) next to the shadows, and a
    // shadow directly in AotContexts can take the name of one (Marshal_Box<int> next to the Marshal_Box_Int32 of
    // Box<int>: CS0102). The shadow keeps its public name and is dropped, so the helper wins whatever order the set
    // iterates in; a helper name that several structs have goes to the first by its full name. Only the helpers that a
    // struct gets in the dialect count. Only the path of the struct itself is compared: the shadow declared around a
    // nested struct is not checked
    private static Dictionary<string, INamedTypeSymbol> CollectHelperOwners(HashSet<INamedTypeSymbol> structTypes,
        ITranspilerDialect dialect)
    {
        var owners = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        foreach (var s in structTypes)
        {
            foreach (var helper in StructHelperMethods.GetNames(s, dialect))
            {
                var path = $"{AotHostNames.AotContextsClassName}.{helper}";
                if (!owners.TryGetValue(path, out var owner) ||
                    string.CompareOrdinal(s.GetFullyQualifiedCsharpName(), owner.GetFullyQualifiedCsharpName()) < 0)
                {
                    owners[path] = s;
                }
            }
        }

        return owners;
    }

    // The structs whose shadows the CPU launcher of the kernel declares
    private static void CollectCpuStructs(IMethodSymbol kernel, HashSet<INamedTypeSymbol> structs)
    {
        kernel.Parameters
            .AsStackEnumerable()
            .Do(structs, static (parameter, collected) =>
                CollectParameterStructs(parameter.Type, HostDialects.Cpu, collected));
        CollectReturnStruct(kernel.ReturnType, HostDialects.Cpu, structs);
    }

    // An array-like parameter whose element a launcher (CUDA or CPU) converts goes through the element's shadow
    private static void CollectParameterStructs(ITypeSymbol type, HashSet<INamedTypeSymbol> structs)
    {
        var marshaledType = type.UnwrapNullableArrayLike() ?? type;
        HostShadowStructs.Collect(
            marshaledType.TryGetArrayLikeElementType(out var element) &&
            (KernelParameterShape.IsConvertedOnCuda(element) || KernelParameterShape.IsConverted(element, HostDialects.Cpu))
                ? element
                : marshaledType,
            structs);
    }

    // The same for one dialect: the element of an array that this dialect's launcher converts
    private static void CollectParameterStructs(ITypeSymbol type, ITranspilerDialect dialect,
        HashSet<INamedTypeSymbol> structs)
    {
        var marshaledType = type.UnwrapNullableArrayLike() ?? type;
        HostShadowStructs.Collect(
            marshaledType.TryGetArrayLikeElementType(out var element) && KernelParameterShape.IsConverted(element, dialect)
                ? element
                : marshaledType,
            structs,
            dialect);
    }

    // [WHY] The auto result array of a kernel that returns a user struct or a Nullable<T> is read back like an [Out]
    // array: element by element through Unmarshal_ when it lays out differently on the dialect's device (#704, #961),
    // otherwise as it is
    private static void CollectReturnStruct(ITypeSymbol returnType, ITranspilerDialect dialect,
        HashSet<INamedTypeSymbol> structs)
    {
        if (KernelParameterShape.IsConvertedReturn(returnType, dialect))
        {
            HostShadowStructs.Collect(returnType, structs, dialect);
        }
    }

}
