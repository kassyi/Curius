namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// The single source of the names that the generated host C# uses for the native shadow structs, their marshaling
/// methods. The side that declares a name and the side that refers to it both go through this module, so a change to a
/// naming rule happens in one place. The names of the module of an assembly are in <see cref="AotModuleNames"/>.
/// </summary>
internal static class AotHostNames
{
    /// <summary>The class that declares the native shadow structs and their marshaling methods.</summary>
    public const string AotContextsClassName = "AotContexts";

    /// <summary>The prefix of the method that copies a host struct to its native shadow struct.</summary>
    public const string MarshalMethodPrefix = "Marshal_";

    /// <summary>The prefix of the method that copies a native shadow struct back to its host struct.</summary>
    public const string UnmarshalMethodPrefix = "Unmarshal_";

    /// <summary>
    /// The prefix of the method that copies device writes back into the arrays held by an <c>in</c> struct parameter.
    /// </summary>
    public const string UnmarshalArraysMethodPrefix = "UnmarshalArrays_";

    /// <summary>
    /// The prefix of the CPU method that replaces each array a host struct holds with a copy, for a kernel argument whose
    /// writes the device never sends back.
    /// </summary>
    public const string CopyArraysMethodPrefix = "CopyArrays_";

    /// <summary>
    /// The prefix of the CPU methods that tell whether a host struct, or any element of a span of it, holds a given array
    /// in an array field at any depth.
    /// </summary>
    public const string HoldsArrayMethodPrefix = "HoldsArray_";

    /// <summary>
    /// The prefix of the methods that add the arrays a host struct holds in its fields, at any depth, to the arrays
    /// that the launcher compares by address with its other arguments.
    /// </summary>
    public const string AliasHeldArraysMethodPrefix = "AliasHeldArrays_";

    /// <summary>
    /// The prefix of the method that describes the fields of an element type for a launch whose arguments overlap
    /// (<see cref="StructLayoutMethodEmitter"/>).
    /// </summary>
    public const string AliasLayoutMethodPrefix = "AliasLayout_";

    /// <summary>
    /// The prefix of the constant that a shadow struct declares for each field, holding the field's type name.
    /// </summary>
    public const string DebugNamePrefix = "DebugName_";

    private const string ContextSuffix = "Context";

    /// <summary>
    /// Returns the <c>global::</c>-qualified name of the host wrapper class that <see cref="WrapperEmitter"/> emits for
    /// <paramref name="kernelClass"/> (<c>global::&lt;namespace&gt;.&lt;name&gt;</c>).
    /// </summary>
    public static string GetHostClassQualifiedName(INamedTypeSymbol kernelClass) =>
        kernelClass.GetFullyQualifiedCsharpName();

    /// <summary>
    /// Appends the C# path of the native shadow struct of <paramref name="symbol"/>:
    /// <c>AotContexts.{Name}</c> (or <c>global::...{KernelClass}.AotContexts.{Name}</c> when <paramref name="kernelClass"/>
    /// is given), or <c>{parent path}.{Name}</c> for a struct nested in a custom struct.
    /// </summary>
    public static ref readonly SourceWriter AppendAotStructPath(this in SourceWriter writer, ISymbol symbol,
        INamedTypeSymbol? kernelClass)
    {
        AppendAotStructPath(writer, symbol, kernelClass, AotShadowNames.Of(kernelClass));
        return ref writer;
    }

    /// <summary>
    /// Appends the path that <see cref="AppendAotStructPath(in SourceWriter, ISymbol, INamedTypeSymbol?)"/> writes
    /// within <c>AotContexts</c> itself.
    /// </summary>
    public static ref readonly SourceWriter AppendAotStructPath(this in SourceWriter writer, ISymbol symbol,
        AotShadowNames names)
    {
        AppendAotStructPath(writer, symbol, kernelClass: null, names);
        return ref writer;
    }

    private static void AppendAotStructPath(in SourceWriter writer, ISymbol symbol, INamedTypeSymbol? kernelClass,
        AotShadowNames names)
    {
        if (GetEnclosingCustomStruct(symbol) is { } parentType)
        {
            AppendAotStructPath(writer, parentType, kernelClass, names);
            writer.Append('.');
        }
        else
        {
            AppendAotContextsQualifier(writer, kernelClass);
        }

        writer.Append(GetNativeStructName(symbol, names));
    }

    /// <summary>Gets the path that <see cref="AppendAotStructPath(in SourceWriter, ISymbol, INamedTypeSymbol?)"/> writes.</summary>
    public static string GetAotStructPath(ISymbol symbol, INamedTypeSymbol? kernelClass) =>
        GetAotStructPath(symbol, kernelClass, AotShadowNames.Of(kernelClass));

    /// <summary>
    /// Gets the path that <see cref="AppendAotStructPath(in SourceWriter, ISymbol, AotShadowNames)"/> writes within
    /// <c>AotContexts</c> itself.
    /// </summary>
    public static string GetAotStructPath(ISymbol symbol, AotShadowNames names) =>
        GetAotStructPath(symbol, kernelClass: null, names);

    private static string GetAotStructPath(ISymbol symbol, INamedTypeSymbol? kernelClass, AotShadowNames names)
    {
        using var writer = new SourceWriter();
        AppendAotStructPath(writer, symbol, kernelClass, names);
        return writer.ToString();
    }

    /// <summary>
    /// The name that the native shadow struct of <paramref name="symbol"/> declares: the type name without a trailing
    /// <c>Context</c>, as C# source spells it (<c>@struct</c>), followed by <c>_</c> and the key of each type argument
    /// when the struct or a class around it is constructed (<c>Box&lt;int&gt;</c> is <c>Box_Int32</c>), so that two
    /// constructions of one generic type declare different shadows. A struct whose readable name another one in the
    /// kernel class has too takes its distinguished name (<see cref="AotShadowNames"/>).
    /// </summary>
    public static string GetNativeStructName(ISymbol symbol, AotShadowNames names)
    {
        if (names.TryGetDistinguished(symbol, out var distinguished))
        {
            return distinguished;
        }

        if (symbol is ITypeSymbol type &&
            (HostShadowStructs.TryGetNullableValue(type, out _) || type is INamedTypeSymbol { IsTupleType: true }))
        {
            using var keyWriter = new SourceWriter();
            AppendKey(keyWriter, symbol, asArgument: false);
            return keyWriter.ToString();
        }

        return symbol is INamedTypeSymbol named
            ? GetDeclaredName(named).ToCSharpIdentifier()
            : TrimContextSuffix(symbol.Name).ToCSharpIdentifier();
    }

    // The name before a keyword is escaped
    private static string GetDeclaredName(INamedTypeSymbol named)
    {
        var name = TrimContextSuffix(named.Name);
        if (HasConstructedArguments(named))
        {
            using var writer = new SourceWriter();
            writer.Append(name);
            if (GetEnclosingCustomStruct(named) is null)
            {
                AppendEnclosingTypeArguments(writer, named.ContainingType);
            }

            AppendTypeArgumentKeys(writer, named);
            name = writer.ToString();
        }

        return AvoidMemberNames(named, name);
    }

    // [WHY] The name is made up (a trailing Context dropped, the keys of the type arguments appended), so it can be the
    // name of a member that the shadow declares (Box<T> with a field Box_Int32: CS0542; DebugName_Value<T> with a field
    // Value_Int32, whose shadow declares the constant DebugName_Value_Int32: CS0542), of the shadow around it
    // (Box<int>.Box_Int32: CS0542) or of a member of that shadow (CS0102), none of which C# lets the struct itself
    // have. An underscore is appended until it is none of them; the declaration and every reference take the name from here.
    // The names of the other structs of the kernel class, and of their helpers, are the matter of AotShadowNames
    private static string AvoidMemberNames(INamedTypeSymbol named, string name)
    {
        var parent = GetEnclosingCustomStruct(named);
        var parentName = parent is null ? null : GetDeclaredName(parent);
        while (HasMemberNamed(named, name) ||
               (parent is not null && (string.Equals(name, parentName, StringComparison.Ordinal) ||
                                       HasMemberNamed(parent, name))))
        {
            name += "_";
        }

        return name;
    }

    // A field of the struct, which its shadow declares together with a DebugName_{field} constant
    private static bool HasMemberNamed(INamedTypeSymbol structType, string name)
    {
        var debugName = name.StartsWith(DebugNamePrefix, StringComparison.Ordinal)
            ? name[DebugNamePrefix.Length..]
            : null;
        foreach (var member in StructAbiMembers.Get(structType))
        {
            if (string.Equals(member.Name, name, StringComparison.Ordinal) ||
                string.Equals(member.Name, debugName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // The arguments of the type itself and of the types around it. A custom struct that directly encloses the type is
    // a parent in the path of the native struct, which names it already; one that encloses it through a class is not
    // in the path, so its arguments are part of the name
    private static bool HasConstructedArguments(INamedTypeSymbol named)
    {
        if (named.TypeArguments.Length > 0)
        {
            return true;
        }

        if (GetEnclosingCustomStruct(named) is not null)
        {
            return false;
        }

        for (var level = named.ContainingType; level is not null; level = level.ContainingType)
        {
            if (level.TypeArguments.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    // Outermost first
    private static void AppendEnclosingTypeArguments(SourceWriter writer, INamedTypeSymbol? container)
    {
        if (container is null)
        {
            return;
        }

        AppendEnclosingTypeArguments(writer, container.ContainingType);
        AppendTypeArgumentKeys(writer, container);
    }

    // [WHY] A type argument that is itself constructed names its arity (Pair<Q<int>> is Pair_Q1_Int32, Pair<Q, int> is
    // Pair_Q_Int32), which keeps most constructions of different arities apart. The separator of a nested type is not
    // in the name, so a few shapes still share one: Pair<Holder<int>.Inner, Q> and Pair<Holder<int>, Inner, Q>.
    // AotShadowNames tells those apart
    private static void AppendTypeArgumentKeys(SourceWriter writer, INamedTypeSymbol type)
    {
        for (var i = 0; i < type.TypeArguments.Length; i++)
        {
            writer.Append('_');
            AppendKey(writer, type.TypeArguments[i], asArgument: true);
        }
    }

    /// <summary>
    /// The custom structs that enclose <paramref name="structSymbol"/>, outermost first, which the native declaration
    /// reproduces as nested partial structs.
    /// </summary>
    public static Stack<INamedTypeSymbol> GetEnclosingCustomStructs(INamedTypeSymbol structSymbol)
    {
        var parents = new Stack<INamedTypeSymbol>();
        var parent = GetEnclosingCustomStruct(structSymbol);
        while (parent is not null)
        {
            parents.Push(parent);
            parent = GetEnclosingCustomStruct(parent);
        }

        return parents;
    }

    /// <summary>Appends the key of a struct in the marshaling method names: <c>Parent_Child</c> for a nested type.</summary>
    /// <remarks>
    /// A <c>Nullable&lt;T&gt;</c> is keyed <c>__curius_nullable_of_{key of T}</c>, which also names its shadow struct.
    /// A constructed type is followed by the key of each type argument (<c>Box_Int32</c>). A struct with a
    /// distinguished name (<see cref="AotShadowNames"/>) has that name as its key.
    /// </remarks>
    public static ref readonly SourceWriter AppendMarshalTypeKey(this in SourceWriter writer, ISymbol symbol,
        AotShadowNames names)
    {
        if (names.TryGetDistinguished(symbol, out var distinguished))
        {
            writer.Append(distinguished);
        }
        else
        {
            AppendKey(writer, symbol, asArgument: false);
        }

        return ref writer;
    }

    // asArgument: the key is that of a type argument or of something inside one, where a constructed type names its
    // arity
    private static void AppendKey(SourceWriter writer, ISymbol symbol, bool asArgument)
    {
        if (symbol is ITypeSymbol type && HostShadowStructs.TryGetNullableValue(type, out var value))
        {
            writer.Append(CuriusInternalNames.Launcher.NullableShadowPrefix);
            AppendKey(writer, value, asArgument);
            return;
        }

        // [WHY] Every tuple is a ValueTuple: (int, long) and (byte, long, short) need keys of their own, and (int A, int B)
        // the key of (int, int), whose shadow it shares. The element count comes first, so that a nested tuple ends
        // where its count says: ((int, int), int, int) is 3_2_..., ((int, int, int), int) is 2_3_...
        if (symbol is INamedTypeSymbol { IsTupleType: true } tuple)
        {
            var elements = tuple.TupleElements;
            writer.Append($"{CuriusInternalNames.Launcher.TupleShadowPrefix}{elements.Length}_");
            for (var i = 0; i < elements.Length; i++)
            {
                writer.AppendIf(i > 0, "_");
                AppendKey(writer, elements[i].Type, asArgument: true);
            }

            return;
        }

        // [WHY] The name of an array-like type says nothing of its element: Memory<int>? and Memory<float>?, and nested
        // Memory<Memory<T>>?, need keys of their own
        if (symbol is ITypeSymbol arrayLike && arrayLike.TryGetArrayLikeElementType(out var element))
        {
            writer.Append(arrayLike is IArrayTypeSymbol ? "Array" : arrayLike.Name).Append('_');
            AppendKey(writer, element, asArgument);
            return;
        }

        // [WHY] The containing type of a type parameter is the type that declares it, whose own key holds the parameter
        // again. A kernel class inside a generic type, which CURI0111 rejects, has such a key
        if (symbol is not ITypeParameterSymbol && symbol.ContainingType is { } parentType)
        {
            AppendKey(writer, parentType, asArgument);
            writer.Append('_');
        }

        writer.Append(symbol.Name);
        if (symbol is INamedTypeSymbol { TypeArguments.Length: > 0 } constructed)
        {
            writer.AppendIf(asArgument, constructed.TypeArguments.Length.ToString());
            AppendTypeArgumentKeys(writer, constructed);
        }
    }

    /// <summary>Appends <c>Marshal_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendMarshalMethodName(this in SourceWriter writer, ISymbol symbol,
        AotShadowNames names)
    {
        writer.Append(MarshalMethodPrefix).AppendMarshalTypeKey(symbol, names);
        return ref writer;
    }

    /// <summary>Appends <c>Unmarshal_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendUnmarshalMethodName(this in SourceWriter writer, ISymbol symbol,
        AotShadowNames names)
    {
        writer.Append(UnmarshalMethodPrefix).AppendMarshalTypeKey(symbol, names);
        return ref writer;
    }

    /// <summary>Appends <c>UnmarshalArrays_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendUnmarshalArraysMethodName(this in SourceWriter writer,
        ISymbol symbol, AotShadowNames names)
    {
        writer.Append(UnmarshalArraysMethodPrefix).AppendMarshalTypeKey(symbol, names);
        return ref writer;
    }

    /// <summary>Appends <c>CopyArrays_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendCopyArraysMethodName(this in SourceWriter writer, ISymbol symbol,
        AotShadowNames names)
    {
        writer.Append(CopyArraysMethodPrefix).AppendMarshalTypeKey(symbol, names);
        return ref writer;
    }

    /// <summary>Appends <c>HoldsArray_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendHoldsArrayMethodName(this in SourceWriter writer, ISymbol symbol,
        AotShadowNames names)
    {
        writer.Append(HoldsArrayMethodPrefix).AppendMarshalTypeKey(symbol, names);
        return ref writer;
    }

    /// <summary>Appends <c>AliasHeldArrays_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendAliasHeldArraysMethodName(this in SourceWriter writer,
        ISymbol symbol, AotShadowNames names)
    {
        writer.Append(AliasHeldArraysMethodPrefix).AppendMarshalTypeKey(symbol, names);
        return ref writer;
    }

    /// <summary>Gets <c>Marshal_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetMarshalMethodName(ISymbol symbol, AotShadowNames names) =>
        GetName(symbol, MarshalMethodPrefix, names);

    /// <summary>Gets <c>Unmarshal_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetUnmarshalMethodName(ISymbol symbol, AotShadowNames names) =>
        GetName(symbol, UnmarshalMethodPrefix, names);

    /// <summary>Gets <c>UnmarshalArrays_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetUnmarshalArraysMethodName(ISymbol symbol, AotShadowNames names) =>
        GetName(symbol, UnmarshalArraysMethodPrefix, names);

    /// <summary>Gets <c>CopyArrays_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetCopyArraysMethodName(ISymbol symbol, AotShadowNames names) =>
        GetName(symbol, CopyArraysMethodPrefix, names);

    /// <summary>Gets <c>AliasHeldArrays_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetAliasHeldArraysMethodName(ISymbol symbol, AotShadowNames names) =>
        GetName(symbol, AliasHeldArraysMethodPrefix, names);

    /// <summary>Gets <c>AliasLayout_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetAliasLayoutMethodName(ISymbol symbol, AotShadowNames names) =>
        GetName(symbol, AliasLayoutMethodPrefix, names);

    /// <summary>
    /// Gets the <c>AliasLayout_</c> method of the struct whose <c>Marshal_</c> method is
    /// <paramref name="marshalMethodName"/>, qualified as that one is.
    /// </summary>
    public static string GetAliasLayoutMethodName(string marshalMethodName)
    {
        var at = marshalMethodName.LastIndexOf('.') + 1;
        var key = at + MarshalMethodPrefix.Length;
        using var writer = new SourceWriter();
        writer.Append(marshalMethodName, 0, at)
            .Append(AliasLayoutMethodPrefix)
            .Append(marshalMethodName, key, marshalMethodName.Length - key);
        return writer.ToString();
    }

    /// <summary>Gets <c>HoldsArray_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetHoldsArrayMethodName(ISymbol symbol, AotShadowNames names) =>
        GetName(symbol, HoldsArrayMethodPrefix, names);

    private static string GetName(ISymbol symbol, string prefix, AotShadowNames names)
    {
        using var writer = new SourceWriter();
        writer.Append(prefix).AppendMarshalTypeKey(symbol, names);
        return writer.ToString();
    }

    /// <summary>Appends <c>AotContexts.Marshal_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static ref readonly SourceWriter AppendQualifiedMarshalMethodName(this in SourceWriter writer, ISymbol symbol,
        INamedTypeSymbol? kernelClass)
    {
        AppendAotContextsQualifier(writer, kernelClass).AppendMarshalMethodName(symbol, AotShadowNames.Of(kernelClass));
        return ref writer;
    }

    /// <summary>Appends <c>AotContexts.Unmarshal_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static ref readonly SourceWriter AppendQualifiedUnmarshalMethodName(this in SourceWriter writer, ISymbol symbol,
        INamedTypeSymbol? kernelClass)
    {
        AppendAotContextsQualifier(writer, kernelClass).AppendUnmarshalMethodName(symbol,
            AotShadowNames.Of(kernelClass));
        return ref writer;
    }

    /// <summary>
    /// Appends <c>AotContexts.UnmarshalArrays_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the
    /// way a kernel wrapper calls it.
    /// </summary>
    public static ref readonly SourceWriter AppendQualifiedUnmarshalArraysMethodName(this in SourceWriter writer,
        ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        AppendAotContextsQualifier(writer, kernelClass).AppendUnmarshalArraysMethodName(symbol,
            AotShadowNames.Of(kernelClass));
        return ref writer;
    }

    /// <summary>Gets <c>AotContexts.CopyArrays_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static string GetQualifiedCopyArraysMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        AppendAotContextsQualifier(writer, kernelClass).AppendCopyArraysMethodName(symbol,
            AotShadowNames.Of(kernelClass));
        return writer.ToString();
    }

    /// <summary>
    /// Gets <c>AotContexts.AliasHeldArrays_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way
    /// a kernel wrapper calls it.
    /// </summary>
    public static string GetQualifiedAliasHeldArraysMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        AppendAotContextsQualifier(writer, kernelClass).AppendAliasHeldArraysMethodName(symbol,
            AotShadowNames.Of(kernelClass));
        return writer.ToString();
    }

    /// <summary>Gets <c>AotContexts.HoldsArray_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static string GetQualifiedHoldsArrayMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        AppendAotContextsQualifier(writer, kernelClass).AppendHoldsArrayMethodName(symbol,
            AotShadowNames.Of(kernelClass));
        return writer.ToString();
    }

    /// <summary>Gets the name that <see cref="AppendQualifiedMarshalMethodName"/> writes.</summary>
    public static string GetQualifiedMarshalMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        writer.AppendQualifiedMarshalMethodName(symbol, kernelClass);
        return writer.ToString();
    }

    /// <summary>Gets the name that <see cref="AppendQualifiedUnmarshalMethodName"/> writes.</summary>
    public static string GetQualifiedUnmarshalMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        writer.AppendQualifiedUnmarshalMethodName(symbol, kernelClass);
        return writer.ToString();
    }

    /// <summary>Gets the name that <see cref="AppendQualifiedUnmarshalArraysMethodName"/> writes.</summary>
    public static string GetQualifiedUnmarshalArraysMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        writer.AppendQualifiedUnmarshalArraysMethodName(symbol, kernelClass);
        return writer.ToString();
    }

    private static ref readonly SourceWriter AppendAotContextsQualifier(in SourceWriter writer,
        INamedTypeSymbol? kernelClass)
    {
        if (kernelClass is not null)
        {
            writer.Append(GetHostClassQualifiedName(kernelClass)).Append('.');
        }

        writer.Append(AotContextsClassName).Append('.');
        return ref writer;
    }

    internal static INamedTypeSymbol? GetEnclosingCustomStruct(ISymbol symbol) =>
        symbol.ContainingType is { } parentType && TypeLayoutCalculator.IsUserStruct(parentType) ? parentType : null;

    private static string TrimContextSuffix(string name) =>
        name.EndsWith(ContextSuffix) ? name[..^ContextSuffix.Length] : name;
}
