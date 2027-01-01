namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether a function gives the reference of its receiver, or of a parameter that it takes by reference, another name:
/// it takes the address, makes a <c>ref</c> of it, or passes it to a function that does. The caller cannot tell where
/// the name goes (a result, a field, memory), so <see cref="AliasedVariables"/> treats the variable as memory.
/// </summary>
/// <remarks>
/// <see cref="ReferenceEscapes"/> follows the reference through the bodies. This class answers for the functions without
/// one: a function that may be overridden gives every reference another name, and one of <c>System</c> or Core is known by
/// its declaration.
/// </remarks>
internal static class ReferenceHandOffs
{
    private static readonly PerCompilationSymbolCache<ISymbol, StrongBox<bool>> s_parameters = new();
    private static readonly PerCompilationSymbolCache<ISymbol, StrongBox<bool>> s_receivers = new();

    /// <summary>The recorded references of a function that may give all of them another name.</summary>
    public const int AllReferences = -1;

    // The struct that the function runs on, then the parameters; the ones past the last bit share it
    private static int GetBit(IParameterSymbol? parameter) => 1 << Math.Min((parameter?.Ordinal ?? -1) + 1, 30);

    /// <summary>
    /// The references that <paramref name="method"/> gives another name, one bit each, as the record of a device function
    /// tells other assemblies.
    /// </summary>
    public static int GetRecordedReferences(IMethodSymbol method, Compilation compilation)
    {
        var references = !method.IsStatic && OfReceiver(method, compilation) ? GetBit(null) : 0;
        foreach (var parameter in method.Parameters)
        {
            references |= OfParameter(method, parameter.Ordinal, compilation) ? GetBit(parameter) : 0;
        }

        return references;
    }

    /// <summary>
    /// Whether the record of <paramref name="method"/>, a device function of another assembly, says that it gives
    /// <paramref name="parameter"/> (<see langword="null"/>: the struct it runs on) another name; <see langword="null"/>
    /// when there is no record.
    /// </summary>
    public static bool? IsRecorded(IMethodSymbol method, IParameterSymbol? parameter, Compilation compilation) =>
        DeviceExportTable.TryFindFunction(method, compilation, out var imported)
            ? (imported.Record.Traits.EscapingReferences & GetBit(parameter)) != 0
            : null;

    /// <summary>Whether a call of <paramref name="method"/> gives its receiver, passed by reference, another name.</summary>
    public static bool OfReceiver(IMethodSymbol method, Compilation compilation)
    {
        if (method.ReducedFrom is { } reduced)
        {
            return OfParameter(reduced, 0, compilation);
        }

        if (method.ContainingType is { IsExtension: true, ExtensionParameter: { } receiver })
        {
            return receiver.RefKind != RefKind.None;
        }

        // An extension method that C# calls by itself (Deconstruct, GetEnumerator) is not given in its reduced form
        return method.IsExtensionMethod
            ? OfParameter(method, 0, compilation)
            : !method.IsStatic && Of(method, null, compilation);
    }

    /// <summary>
    /// Whether a call of <paramref name="method"/> gives the variable passed to the parameter <paramref name="ordinal"/>
    /// another name.
    /// </summary>
    public static bool OfParameter(IMethodSymbol method, int ordinal, Compilation compilation)
    {
        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        return ordinal >= definition.Parameters.Length ||
               (definition.Parameters[ordinal] is { RefKind: not RefKind.None } parameter &&
                Of(definition, parameter, compilation));
    }

    private static bool Of(IMethodSymbol method, IParameterSymbol? parameter, Compilation compilation)
    {
        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        var cache = (parameter == null ? s_receivers : s_parameters).For(compilation);
        ISymbol key = parameter == null ? definition : parameter;
        return cache.TryGetValue(key, out var known)
            ? known.Value
            : cache.GetOrAdd(key, new StrongBox<bool>(Find(definition, parameter, compilation))).Value;
    }

    private static bool Find(IMethodSymbol method, IParameterSymbol? parameter, Compilation compilation)
    {
        if (MayRunAnotherBody(method) || DeviceFunctionBodies.NamesOtherParameters(method))
        {
            return true;
        }

        if (!DeviceFunctionBodies.TryGet(method, compilation, out _))
        {
            // Written by the compiler: an accessor of an automatic property, a member of a record
            if (method.IsImplicitlyDeclared || IsAutomaticAccessor(method))
            {
                return RunsUserGetter(method);
            }

            if (IsLibrary(method))
            {
                return FindLibrary(method, parameter);
            }
        }

        return ReferenceEscapes.GivesAway(method, parameter, compilation);
    }

    /// <summary>
    /// Whether a call of <paramref name="method"/> may run a body other than its own: an override, the member of the type
    /// argument, or what a delegate or a function pointer holds.
    /// </summary>
    public static bool MayRunAnotherBody(IMethodSymbol method) =>
        method.IsVirtual || method.IsAbstract || (method.IsOverride && !method.ContainingType.IsValueType) ||
        method.MethodKind is MethodKind.DelegateInvoke or MethodKind.FunctionPointerSignature;

    // The Deconstruct that the compiler writes for a record reads each property, also one with a body
    private static bool RunsUserGetter(IMethodSymbol method) =>
        method is { Name: WellKnownMemberNames.DeconstructMethodName, ContainingType: { IsRecord: true } record } &&
        method.Parameters
            .AsStackEnumerable()
            .Any(record, static (parameter, type) => type.GetMembers(parameter.Name)
                .AsStackEnumerable()
                .Any(static member => member is IPropertySymbol property && StructAbiMembers.HasAccessorFunctions(property)));

    private static bool IsAutomaticAccessor(IMethodSymbol method) =>
        method.AssociatedSymbol is IPropertySymbol { IsIndexer: false, RefKind: RefKind.None } property &&
        method.ContainingType is { TypeKind: TypeKind.Struct } &&
        !StructAbiMembers.HasAccessorFunctions(property);

    private static bool IsLibrary(IMethodSymbol method) =>
        DeviceIntrinsicEffects.IsInSystem(method.ContainingType) ||
        (method.ContainingType is { } type && type.ContainingNamespace.IsCoreNamespace() &&
         !method.HasAttribute(KnownAttributes.GpuDeviceFunction));

    // [WHY] A struct cannot return a ref to its own field without [UnscopedRef], so the ref of an indexer of a view
    // (Span<T>) names memory
    private static bool FindLibrary(IMethodSymbol method, IParameterSymbol? parameter) => parameter == null
        ? method.ReturnType is IPointerTypeSymbol || IsUnscoped(method) ||
          (method.AssociatedSymbol is { } member && IsUnscoped(member))
        : DeviceIntrinsicEffects.IsAddressIntrinsic(method) || HoldsAddress(method.ReturnType) ||
          method.RefKind != RefKind.None ||
          (!method.IsStatic && HoldsAddress(method.ContainingType)) ||
          method.Parameters
              .AsStackEnumerable()
              .Any(static p => p.RefKind is RefKind.Ref or RefKind.Out && HoldsAddress(p.Type));

    private static bool IsUnscoped(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (attribute.AttributeClass is { Name: "UnscopedRefAttribute" })
            {
                return true;
            }
        }

        return false;
    }

    private static bool HoldsAddress(ITypeSymbol? type, int depth = 0)
    {
        if (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol ||
            type is { IsRefLikeType: true } or { SpecialType: SpecialType.System_IntPtr or SpecialType.System_UIntPtr })
        {
            return true;
        }

        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } || depth > 8)
        {
            return depth > 8;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field && HoldsAddress(field.Type, depth + 1))
            {
                return true;
            }
        }

        return false;
    }
}
