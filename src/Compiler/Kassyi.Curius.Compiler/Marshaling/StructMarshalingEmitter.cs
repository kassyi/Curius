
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
                writer.Append(s.GetLayoutText(isCuda));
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
        var names = AotShadowNames.Of(kernel.ContainingType);
        var structTypes = CollectUniqueStructs([kernel], names, null);
        var declaredOnCpu = CollectCpuStructs(kernel);

        var sources = ImmutableArray.CreateBuilder<StructHostSource>(structTypes.Length);
        var launcherAssembly = kernel.ContainingAssembly;
        var resolves = HeldArrayGate.Resolves(kernel);
        foreach (var s in structTypes)
        {
            // The CPU may reach the struct only under other tuple element names
            var hasCpu = declaredOnCpu
                .AsStackEnumerable()
                .Any(s, static (declared, type) => AotShadowNames.IsSameStruct(declared, type));
            sources.Add(new StructHostSource(
                AotHostNames.GetAotStructPath(s, names),
                RenderStructForDialect(s, names, HostDialects.Cuda, launcherAssembly, resolves),
                hasCpu ? RenderStructForDialect(s, names, HostDialects.Cpu, launcherAssembly, resolves) : string.Empty,
                GeneratedMemberAccessibility.OfShadowed(s).ChooseIn(kernel.ContainingType),
                resolves,
                resolves && hasCpu));
        }

        return sources.MoveToImmutable().AsEquatableArray();
    }

    /// <summary>
    /// Adds the <c>AliasLayout_</c> methods to the structs that <see cref="RenderStructs"/> rendered for
    /// <paramref name="kernel"/>, for each dialect whose launcher may convert overlapping arguments
    /// (<see cref="LaunchAliasPlan.HasConversions"/>).
    /// </summary>
    internal static EquatableArray<StructHostSource> AddAliasLayouts(IMethodSymbol kernel,
        EquatableArray<StructHostSource> sources, bool onCuda, bool onCpu)
    {
        if (sources.Length == 0 || (!onCuda && !onCpu))
        {
            return sources;
        }

        // The same walk as RenderStructs, so the structs come in the order of their sources
        var names = AotShadowNames.Of(kernel.ContainingType);
        var structTypes = CollectUniqueStructs([kernel], names, null);
        var added = ImmutableArray.CreateBuilder<StructHostSource>(sources.Length);
        for (var i = 0; i < sources.Length; i++)
        {
            var type = structTypes[i];
            added.Add(sources[i].WithLayouts(
                onCuda ? StructLayoutMethodEmitter.Render(type, names, HostDialects.Cuda, kernel.ContainingAssembly) : "",
                onCpu && sources[i].CpuText.Length > 0
                    ? StructLayoutMethodEmitter.Render(type, names, HostDialects.Cpu, kernel.ContainingAssembly)
                    : ""));
        }

        return added.MoveToImmutable().AsEquatableArray();
    }

    // [WHY] The overloads that resolve the arrays a kernel assigned come after the others, which every launch whose
    // kernel cannot show such an assignment to its caller calls as before (HeldArrayGate)
    private static string RenderStructForDialect(INamedTypeSymbol s, AotShadowNames names,
        ITranspilerDialect dialect, IAssemblySymbol launcherAssembly, bool resolves)
    {
        if (HostShadowStructs.TryGetNullableValue(s, out _))
        {
            return NullableShadowEmitter.Render(NullableShadowPlan.Create(s, dialect, names), dialect, resolves);
        }

        var helpers = StructHelperMethods.Of(s, dialect);
        var structLayout = TypeLayoutCalculator.GetStructLayout(s, dialect);
        using var writer = new SourceWriter();
        NativeStructEmitter.WriteNativeStructDeclaration(writer, names, s, structLayout, dialect, launcherAssembly);
        StructMarshalMethodEmitter.WriteMarshalMethod(writer, names, s, structLayout, dialect, launcherAssembly,
            resolves);
        WriteUnmarshalMethods(writer, names, s, structLayout, dialect, launcherAssembly, helpers, resolves: false);
        if (resolves)
        {
            WriteUnmarshalMethods(writer, names, s, structLayout, dialect, launcherAssembly, helpers, resolves: true);
        }

        if (helpers.Has(StructHelpers.HeldArrays))
        {
            StructArrayHelperEmitter.WriteAliasHeldArraysMethod(writer, names, s, structLayout, dialect,
                launcherAssembly);
        }

        if (helpers.Has(StructHelpers.CopyArrays))
        {
            StructArrayHelperEmitter.WriteCopyArraysMethod(writer, names, s, structLayout, launcherAssembly);
        }

        if (helpers.Has(StructHelpers.HoldsArray))
        {
            StructArrayHelperEmitter.WriteHoldsArrayMethods(writer, names, s, structLayout, launcherAssembly);
        }

        return writer.ToString();
    }

    // Unmarshal_, and UnmarshalArrays_ for a struct that holds arrays
    private static void WriteUnmarshalMethods(SourceWriter writer, AotShadowNames names, INamedTypeSymbol s,
        StructLayoutInfo structLayout, ITranspilerDialect dialect, IAssemblySymbol launcherAssembly,
        StructHelpers helpers, bool resolves)
    {
        StructUnmarshalMethodEmitter.WriteUnmarshalMethod(writer, names, s, structLayout, dialect, launcherAssembly,
            resolves);
        if (helpers.Has(StructHelpers.HeldArrays))
        {
            StructUnmarshalMethodEmitter.WriteUnmarshalArraysMethod(writer, names, s, structLayout, dialect,
                launcherAssembly, resolves);
        }
    }

    /// <summary>
    /// Collects the custom structs of the kernel signatures, one per name in <paramref name="names"/>. Two structs that
    /// still share one have the same C# path in two assemblies: the second is skipped and, when
    /// <paramref name="duplicates"/> is given, recorded (CURI0058).
    /// </summary>
    internal static ImmutableArray<INamedTypeSymbol> CollectUniqueStructs(IEnumerable<IMethodSymbol> kernels,
        AotShadowNames names,
        ImmutableArray<(INamedTypeSymbol Kept, INamedTypeSymbol Duplicate, string Name)>.Builder? duplicates)
    {
        var structTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var kernel in kernels)
        {
            structTypes.UnionWith(CollectStructs(kernel));
        }

        var byName = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        var unique = ImmutableArray.CreateBuilder<INamedTypeSymbol>(structTypes.Count);
        foreach (var s in structTypes)
        {
            var name = AotHostNames.GetAotStructPath(s, names);
            if (!byName.TryGetValue(name, out var kept))
            {
                byName.Add(name, s);
                unique.Add(s);
            }
            else if (!AotShadowNames.IsSameStruct(kept, s))
            {
                duplicates?.Add((kept, s, name));
            }
        }

        return unique.ToImmutable();
    }

    /// <summary>
    /// Collects the structs whose shadows a launcher of <paramref name="kernel"/> declares, in either dialect.
    /// </summary>
    /// <remarks>
    /// [WHY] A set of its own for each kernel: the walk takes a construction that grows out of one it has met
    /// (<c>V&lt;V&lt;int&gt;&gt;</c> after <c>V&lt;int&gt;</c>) for an endless one, and another kernel may have met it.
    /// </remarks>
    internal static HashSet<INamedTypeSymbol> CollectStructs(IMethodSymbol kernel)
    {
        var structs = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        kernel.Parameters
            .AsStackEnumerable()
            .Do(structs, static (parameter, collected) => CollectParameterStructs(parameter.Type, collected));
        CollectReturnStruct(kernel.ReturnType, HostDialects.Cuda, structs);
        CollectReturnStruct(kernel.ReturnType, HostDialects.Cpu, structs);
        CollectBufferStructs(kernel, structs);
        return structs;
    }

    /// <summary>
    /// Collects the structs whose shadows the CPU launcher of <paramref name="kernel"/> declares.
    /// </summary>
    internal static HashSet<INamedTypeSymbol> CollectCpuStructs(IMethodSymbol kernel)
    {
        var structs = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        kernel.Parameters
            .AsStackEnumerable()
            .Do(structs, static (parameter, collected) =>
                CollectParameterStructs(parameter.Type, HostDialects.Cpu, collected));
        CollectReturnStruct(kernel.ReturnType, HostDialects.Cpu, structs);
        CollectBufferStructs(kernel, structs);
        return structs;
    }

    // The typed Launch{Name}Ptr of an overloaded kernel takes a GpuBuffer of the shadow of each element,
    // converted or not. An array that the kernel assigns has no buffer (KernelParameterShape.BufferElementTypeName)
    private static void CollectBufferStructs(IMethodSymbol kernel, HashSet<INamedTypeSymbol> structs)
    {
        if (!IsOverloaded(kernel))
        {
            return;
        }

        foreach (var parameter in kernel.Parameters)
        {
            var type = parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type;
            if (!ArrayReferenceParameters.IsWritten(parameter) &&
                type.TryGetArrayLikeElementType(out var element) &&
                KernelParameterShape.IsShadowStructElement(element))
            {
                HostShadowStructs.Collect(element, structs);
            }
        }
    }

    // The rule of KernelClassModel.IsOverloaded. [WHY] The kernels are counted and not compared with this one: the
    // members of a type hold the defining part of a partial method, and kernel can be the implementing part
    private static bool IsOverloaded(IMethodSymbol kernel)
    {
        var count = 0;
        foreach (var member in kernel.ContainingType.GetMembers(kernel.Name))
        {
            if (member is IMethodSymbol method && method.HasAttribute(KnownAttributes.GpuKernel))
            {
                count++;
            }
        }

        return count > 1;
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
