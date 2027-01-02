namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The intrinsics that <see cref="DeviceFunctionEffects"/> classifies by name: those that write memory, and the pure
/// math and views.
/// </summary>
internal static class DeviceIntrinsicEffects
{
    // The atomics, asynchronous copies, inline PTX, barriers, fences and warp operations
#pragma warning disable CDEV0003 // The warp type is checked with its namespace
    internal static bool IsMemoryIntrinsic(IMethodSymbol method) =>
        method.Name.StartsWith("Atomic", StringComparison.Ordinal) ||
        method.Name.StartsWith(TypeConstants.GpuMacros.CopyAsync, StringComparison.Ordinal) ||
        method.Name.StartsWith(TypeConstants.GpuMacros.InlinePtx, StringComparison.Ordinal) ||
        method.Name.StartsWith("Sync", StringComparison.Ordinal) ||
        method.Name.StartsWith("Fence", StringComparison.Ordinal) ||
        SyncIntrinsicClassifier.Classify(method).Kind != SyncIntrinsicKind.None ||
        (method.ContainingType is { Name: TypeConstants.WarpType } warp && warp.ContainingNamespace.IsCoreNamespace());
#pragma warning restore CDEV0003

    /// <summary>
    /// Whether <paramref name="method"/> is a Core <c>Gpu</c> reduction (<c>ReductionAdd</c>): an atomic without a result,
    /// which <see cref="IsMemoryIntrinsic"/> does not match by name.
    /// </summary>
#pragma warning disable CDEV0003 // The Gpu type is checked with its namespace
    internal static bool IsReductionIntrinsic(IMethodSymbol method) =>
        method.ContainingType is { Name: TypeConstants.GpuType, ContainingType: null } gpu &&
        gpu.ContainingNamespace.IsCoreNamespace() &&
        method.Name.StartsWith("Reduction", StringComparison.Ordinal);
#pragma warning restore CDEV0003

    /// <summary>
    /// Whether <paramref name="method"/> is a Core <c>Gpu</c> intrinsic that needs the address of the variable it is given
    /// by reference itself, not the address of a copy: <c>ConvertToSharedMemory</c> (turns it into a number), every
    /// <c>CopyAsync</c> operation (the hardware writes the destination and reads the source later),
    /// <c>LoadCachedGlobal</c> and <c>StoreCachedGlobal</c> (the address must be in global memory) and every
    /// <c>MBarrier</c> operation (the barrier object lives at that address). Only a member with a reference, pointer or
    /// <c>ref struct</c> parameter can be given an address: a <c>Span&lt;T&gt;</c> made by <c>new Span&lt;T&gt;(ref x)</c>
    /// or <c>MemoryMarshal.CreateSpan(ref x, n)</c> carries the address of <c>x</c>, which is not address taking until
    /// it reaches such a member. A type parameter that <c>allows ref struct</c> counts too: inside a generic device
    /// function the callee is constructed with it, not with the span. The one caller is the address walk of
    /// SuspensionAnalysis (ReachesAddressTaking, which UnalignedReceiver asks before copying a receiver); it passes the
    /// constructed method of each invocation, so a parameter shows the type argument when one is known.
    /// </summary>
#pragma warning disable CDEV0003 // The Gpu type is checked with its namespace
    internal static bool IsAddressIntrinsic(IMethodSymbol method) =>
        method.ContainingType is { Name: TypeConstants.GpuType, ContainingType: null } gpu &&
        gpu.ContainingNamespace.IsCoreNamespace() &&
        // [WHY] By prefix: a new copy or barrier member missed here would run on a copy that is gone when the hardware
        // writes it, while a member wrongly matched only keeps a call off the copy
        (method.Name.StartsWith("MBarrier", StringComparison.Ordinal) ||
         method.Name.StartsWith(TypeConstants.GpuMacros.CopyAsync, StringComparison.Ordinal) ||
         method.Name is "ConvertToSharedMemory" or "LoadCachedGlobal" or "StoreCachedGlobal") &&
        method.Parameters
            .AsStackEnumerable()
            .Any(static parameter => parameter.RefKind != RefKind.None || parameter.Type is IPointerTypeSymbol ||
                                     parameter.Type.IsRefLikeType ||
                                     parameter.Type is ITypeParameterSymbol { AllowsRefLikeType: true });
#pragma warning restore CDEV0003

    // The math of System (Math, MathF, the methods of the primitive types), System.Numerics, FastMath, Gpu.NotNull
    // (which returns its argument or throws), and the constructors of value types that have no body (the vector types,
    // Nullable<T>, spans)
#pragma warning disable CDEV0003 // The types are checked with their namespaces
    internal static bool IsPureIntrinsic(IMethodSymbol method)
    {
        var type = method.ContainingType;
        if (type == null)
        {
            return false;
        }

        // [WHY] A constructor of a struct of another assembly runs a body that is not seen here
        if (method.MethodKind == MethodKind.Constructor && type.IsValueType)
        {
            return method.IsImplicitlyDeclared || IsInSystem(type) ||
                   (type.ContainingNamespace.IsCoreNamespace() && type.DeclaringSyntaxReferences.IsEmpty);
        }

        if (method is { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol property } &&
            SpanWriteClassifier.ClassifyProperty(property) is not (SpanPropertyKind.None or SpanPropertyKind.Unsupported))
        {
            return true;
        }

        // Nullable<T>.GetHashCode, ValueType.Equals: they call the member that a user struct overrides
        if (type.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum or
                SpecialType.System_Nullable_T &&
            (method.IsOverride || method.IsVirtual))
        {
            return false;
        }

        var ns = type.ContainingNamespace;
        return SpanWriteClassifier.IsPureViewMethod(method) ||
               GpuMacroClassifier.Classify(method).Kind == GpuMacroKind.NotNull ||
               (((type.SpecialType != SpecialType.None && type.SpecialType != SpecialType.System_Array) ||
                 (ns.IsSystemNamespace() && type.Name is TypeConstants.MathType or TypeConstants.MathFType) ||
                 (ns.IsSystemOrNumerics() && !ns.IsSystemNamespace()) ||
                 (ns.IsCoreNamespace() && type.Name == FastMathType)) &&
                HasPlainArguments(method));
    }

    /// <summary>
    /// Whether <paramref name="method"/>, which has no body here, is the getter of a <c>System</c> struct
    /// (<c>ArraySegment&lt;T&gt;.Count</c>), which reads the struct, or an operator or a conversion of <c>System</c>
    /// (<c>span == span</c>, <c>T[]</c> to <c>Span&lt;T&gt;</c>), which compares or wraps its operands.
    /// </summary>
    internal static bool IsSystemRead(IMethodSymbol method) =>
        IsInSystem(method.ContainingType) &&
        (method.MethodKind is MethodKind.Conversion or MethodKind.UserDefinedOperator ||
         (method.MethodKind == MethodKind.PropertyGet && IsPlainSystemType(method.ContainingType)));

    /// <summary>Whether <paramref name="type"/> is declared in <c>System</c> or a namespace inside it.</summary>
    internal static bool IsInSystem(ITypeSymbol? type)
    {
        var ns = type?.ContainingNamespace;
        while (ns?.ContainingNamespace is { IsGlobalNamespace: false } outer)
        {
            ns = outer;
        }

        // A type that the user declares in a namespace of that name is not one of the library
        return ns is { Name: TypeConstants.SystemNamespace } && type!.DeclaringSyntaxReferences.IsEmpty;
    }

    /// <summary>
    /// Whether the properties of <paramref name="type"/>, a value of the library, only read or write the value or the
    /// elements it views. Device code gets a <c>Memory&lt;T&gt;</c> only as an argument, where it is an array view: no
    /// <c>MemoryManager</c> of the user runs for its <c>Span</c>.
    /// </summary>
    internal static bool IsPlainSystemType(ITypeSymbol? type) =>
        IsInSystem(type) &&
        (type is { SpecialType: SpecialType.System_String or SpecialType.System_Array } ||
         type!.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T || IsSystemSequence(type) ||
         type is INamedTypeSymbol { Name: "Memory" or "ReadOnlyMemory", IsValueType: true } ||
         (type is INamedTypeSymbol { IsValueType: true } named &&
          (named.IsTupleType || !named.IsGenericType || IsVectorNamespace(named.ContainingNamespace))));

    /// <summary>
    /// Whether <paramref name="type"/> is a sequence of the library whose enumerator, <c>Length</c> and <c>Slice</c> run
    /// no user code.
    /// </summary>
    internal static bool IsSystemSequence(ITypeSymbol? type) =>
        type is { SpecialType: SpecialType.System_String } ||
        (type is INamedTypeSymbol { Name: "Span" or "ReadOnlySpan" or "ArraySegment" or "ImmutableArray" or "List" } &&
         IsInSystem(type));

    private static bool IsVectorNamespace(INamespaceSymbol ns) =>
        ns is { Name: "Numerics", ContainingNamespace.Name: TypeConstants.SystemNamespace } or
            { Name: "Intrinsics", ContainingNamespace.Name: "Runtime" };

    /// <summary>
    /// Whether <paramref name="method"/>, which has <c>ref</c> / <c>out</c> parameters and no body, writes nothing but the
    /// variables they name: not a neighbour of one (<c>Vector128.StoreUnsafe</c>, <c>Unsafe.InitBlock</c>), and nothing
    /// through another argument (<c>int.TryFormat(span, out n)</c>).
    /// </summary>
    internal static bool WritesOnlyReferences(IMethodSymbol method) =>
        HasPlainArguments(method) &&
        (!IsInSystem(method.ContainingType) || method.ReturnsByRef || method.ReturnsByRefReadonly ||
         !(IsVectorNamespace(method.ContainingNamespace) ||
           method.ContainingType is { Name: "Unsafe" or "MemoryMarshal" or "NativeMemory" }));

    // Vector3.CopyTo, Vector.Store, string.Join, Convert.ToInt32(object): a member that is given memory may write it, and
    // one that is given an object, an interface, a delegate or a T may call back what the user wrote
    private static bool HasPlainArguments(IMethodSymbol method)
    {
        if (method.ReturnsVoid && !method.Parameters.AsStackEnumerable().Any(static p => p.RefKind is RefKind.Ref or RefKind.Out))
        {
            return false;
        }

        foreach (var parameter in method.Parameters)
        {
            if (parameter.RefKind is RefKind.Ref or RefKind.Out)
            {
                continue;
            }

            var type = parameter.Type.UnwrapNullable() ?? parameter.Type;
            var isPlain = type is INamedTypeSymbol { Name: "ReadOnlySpan", TypeArguments: [var item] }
                ? item is { SpecialType: not SpecialType.None, IsValueType: true }
                : type is { SpecialType: SpecialType.System_String } or { TypeKind: TypeKind.Enum } ||
                  (type is INamedTypeSymbol { IsValueType: true } value && !type.IsSpanOrReadOnlySpan() &&
                   (value.SpecialType != SpecialType.None || value.ContainingNamespace.IsCoreNamespace() ||
                    IsPlainSystemType(value)));
            if (!isPlain)
            {
                return false;
            }
        }

        return true;
    }
#pragma warning restore CDEV0003

    private const string FastMathType = "FastMath";
}
