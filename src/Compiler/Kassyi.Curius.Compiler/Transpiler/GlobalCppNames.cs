using Kassyi.Curius.Compiler.Instantiation;
using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Derives the names that share the global C++ scope (types, template parameters, device functions) from their symbols with
/// <see cref="CuriusNameEncoding.Encode"/>, so that distinct C# paths never share one C++ name.
/// </summary>
internal static class GlobalCppNames
{
    /// <summary>Names longer than this are shortened by <see cref="Shorten"/>.</summary>
    public const int ShortenThreshold = 200;

    private const int HashLength = 10;
    private const string HashMarker = "_h";

    // Shortened name -> full name. Only names over the threshold are recorded, so the table stays small.
    private static readonly ConcurrentDictionary<string, string> s_shortenedNames = new(StringComparer.Ordinal);

    /// <summary>
    /// Looks up the unshortened full name for a shortened identifier.
    /// </summary>
    public static bool TryGetFullName(string shortenedName, [NotNullWhen(true)] out string? fullName) =>
        s_shortenedNames.TryGetValue(shortenedName, out fullName);

    // [WHY] A type or function is referenced from many sites; its name is derived once per definition symbol. Source
    // symbols are shared by every semantic model of a compilation, and the table drops them with the compilation.
    private static readonly ConditionalWeakTable<ISymbol, string> s_typeNames = new();
    private static readonly ConditionalWeakTable<ISymbol, string> s_functionNames = new();
    private static readonly ConditionalWeakTable<ISymbol, string> s_functionPathBodies = new();
    private static readonly ConditionalWeakTable<ISymbol, string> s_constructorNames = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, StrongBox<int>> s_collisionOrdinals = new();

    /// <summary>
    /// Whether a reference to <paramref name="type"/> or to one of its instance members uses the encoded name: an
    /// <see cref="EmittedUserTypes.IsEmittedUserType">emitted user struct</see> that <paramref name="dialect"/> does
    /// not map to a type of its own.
    /// </summary>
    public static bool IsEncodedUserType(INamedTypeSymbol type, ITranspilerDialect dialect) =>
        EmittedUserTypes.IsEncodedUserType(type, dialect);

    /// <summary>Returns <c>__curius_ty_{path}</c> for <paramref name="type"/>.</summary>
    /// <remarks>
    /// A constructed generic type encodes its type arguments so each specialization is emitted as a distinct
    /// monomorphized struct; an unconstructed generic definition carries its arity (<c>_a{n}</c>).
    /// </remarks>
    public static string GetTypeName(INamedTypeSymbol type) =>
        s_typeNames.GetValue(type, static symbol =>
            // A struct of metadata has no declaration order; its assembly recorded the name it gave it, which a collision
            // ordinal (_o{n}) may be part of
            DeviceExportTable.TryGetRecordedName(symbol, out var recorded)
                ? recorded
                : Shorten(CuriusNameEncoding.TypePrefix, CuriusNameEncoding.Encode(GetTypePath((INamedTypeSymbol)symbol))));

    /// <summary>
    /// Whether <see cref="GetTypeName"/> has a name for <paramref name="type"/>: the name grammar has no form for the
    /// signature of a function pointer, which a type argument can hold (<c>Tag&lt;delegate*&lt;int, int&gt;[]&gt;</c>).
    /// </summary>
    public static bool HasTypeName(INamedTypeSymbol type) => !GpuCodeConstraints.HoldsFunctionPointerTypeArgument(type);

    /// <summary>
    /// Returns <paramref name="prefix"/> followed by the encoded path of <paramref name="type"/>, for a C++ name that
    /// Curius makes up for one type.
    /// </summary>
    public static string GetTypeDerivedName(string prefix, INamedTypeSymbol type) =>
        Shorten(prefix, CuriusNameEncoding.Encode(GetTypePath(type)));

    /// <summary>
    /// Returns <c>__curius_ctor_{type path}</c> for a user-defined struct constructor, with <c>_o{n}</c> when the
    /// struct declares more than one constructor.
    /// </summary>
    public static string GetConstructorName(IMethodSymbol constructor) =>
        s_constructorNames.GetValue(constructor, static symbol =>
        {
            var ctor = (IMethodSymbol)symbol;
            // A constructor of metadata has no declaration order; its assembly recorded the name
            if (DeviceExportTable.TryGetRecordedName(ctor, out var recorded))
            {
                return recorded;
            }

            var body = CuriusNameEncoding.Encode(GetTypePath(ctor.ContainingType));
            var ordinal = GetConstructorOverloadOrdinal(ctor);
            if (ordinal >= 0)
            {
                body += "_o" + ordinal.ToString(CultureInfo.InvariantCulture);
            }

            return Shorten(CuriusInternalNames.Lowering.ConstructorPrefix, body);
        });

    /// <summary>
    /// Returns <c>__curius_fn_{type path}__{name}</c> for a device function, with <c>_o{n}</c> when its containing type
    /// declares more than one method with that name.
    /// </summary>
    /// <remarks>
    /// Every overload gets its own C++ name, so the call that C# bound is the call that runs; C++ overload resolution,
    /// which differs from C# (an <c>int</c> argument is ambiguous between <c>long</c> and <c>double</c>), never applies.
    /// </remarks>
    public static string GetFunctionName(IMethodSymbol method) =>
        s_functionNames.GetValue(
            GetDefinition(method),
            static symbol =>
            {
                var m = (IMethodSymbol)symbol;
                if ((m.MethodKind == MethodKind.Conversion || StructTruthOperatorEmitter.IsTruthOperator(m)) &&
                    DeviceExportTable.TryGetRecordedName(m, out var recorded))
                {
                    return recorded;
                }

                return Shorten(CuriusNameEncoding.FunctionPrefix, GetFunctionPathBody(m));
            });

    /// <summary>
    /// Returns <c>__curius_k_{type path}__{name}</c>, the exported entry point of a kernel, with <c>_o{n}</c> when its
    /// containing type declares more than one method with that name.
    /// </summary>
    /// <remarks>
    /// This is the only source of the entry point name: the C++ definition, the CUDA <c>GetFunction</c> lookup and the
    /// CPU export lookup all use it, together with <see cref="GetKernelDerivedName"/>. A path that has no symbol emits nothing
    /// that needs these names; it never builds a fallback name from the syntax.
    /// </remarks>
    public static string GetKernelName(IMethodSymbol kernel) =>
        GetKernelDerivedName(CuriusNameEncoding.KernelPrefix, kernel);

    /// <summary>
    /// Returns <paramref name="prefix"/> followed by the body of the entry point name, for the names that belong to one
    /// kernel: the CPU export, the per-thread context and the managed state machine.
    /// </summary>
    public static string GetKernelDerivedName(string prefix, IMethodSymbol kernel) =>
        Shorten(prefix, GetFunctionPathBody(kernel));

    // [WHY] A function of metadata has no declaration order (_o{n}); the body of its name comes from the name its
    // assembly recorded (the full one when it was shortened), so every name derived from it matches that assembly
    private static string GetFunctionPathBody(IMethodSymbol method) =>
        s_functionPathBodies.GetValue(
            GetDefinition(method),
            static symbol =>
            {
                var m = (IMethodSymbol)symbol;
                return m.DeclaringSyntaxReferences.IsEmpty && DeviceExportTable.TryFind(m, out var imported) &&
                       imported.Record.Kind == DeviceExportRecord.FunctionKind
                    ? GetRecordedPath(imported.Record)
                    : CuriusNameEncoding.Encode(GetFunctionPath(m));
            });

    /// <summary>The C# path of <paramref name="method"/>: the path of its containing type and the method.</summary>
    public static GlobalNamePath GetFunctionPath(IMethodSymbol method)
    {
        var definition = GetDefinition(method);
        if (GenericInstanceTable.TryGet(definition, out var instance))
        {
            return GenericInstanceNames.GetInstancePath(instance);
        }

        return GetTypePath(definition.ContainingType).Append(new GlobalNameSegment(definition.Name,
            arity: definition.Arity, overloadOrdinal: GetOverloadOrdinal(definition)));
    }

    private static IMethodSymbol GetDefinition(IMethodSymbol method)
    {
        if (method.MethodKind == MethodKind.Conversion || StructTruthOperatorEmitter.IsTruthOperator(method))
        {
            return method;
        }

        // A member of an extension block is named as the static method of its class that C# compiles it to
        var definition = ExtensionBlocks.GetImplementation((method.ReducedFrom ?? method).OriginalDefinition);
        return definition.PartialDefinitionPart ?? definition;
    }

    private static int GetConstructorOverloadOrdinal(IMethodSymbol constructor)
    {
        constructor = GetDefinition(constructor);
        var constructors = constructor.ContainingType.InstanceConstructors;
        var candidates = new ISymbol[constructors.Length];
        var count = 0;
        foreach (var candidate in constructors)
        {
            if (!candidate.IsImplicitlyDeclared &&
                (candidate.TryGetDeclaringSyntax<ConstructorDeclarationSyntax>(out _) || candidate.IsPrimaryConstructor()))
            {
                candidates[count++] = candidate;
            }
        }

        if (count <= 1)
        {
            return -1;
        }

        Array.Sort(candidates, 0, count, DeclarationOrderComparer.Instance);
        var ordinal = candidates
            .AsStackEnumerable()
            .Take(count)
            .IndexOf(constructor, static (candidate, target) => candidate.IsEqualTo(target));
        if (ordinal >= 0)
        {
            return ordinal;
        }

        throw new InvalidOperationException(
            $"The constructor is not a member of '{constructor.ContainingType.Name}'.");
    }

    /// <summary>
    /// The position of <paramref name="method"/> among the ordinary methods with the same name in its containing type,
    /// in declaration order, or -1 when the name is not overloaded.
    /// </summary>
    /// <remarks>Partial types order their parts by file path like file types do.</remarks>
    public static int GetOverloadOrdinal(IMethodSymbol method)
    {
        method = GetDefinition(method);
        var members = method.ContainingType.GetMembers(method.Name);
        var candidates = new ISymbol[members.Length];
        var count = 0;
        foreach (var member in members)
        {
            if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.Conversion })
            {
                candidates[count++] = member;
            }
        }

        if (count <= 1)
        {
            return -1;
        }

        Array.Sort(candidates, 0, count, DeclarationOrderComparer.Instance);
        var ordinal = candidates
            .AsStackEnumerable()
            .Take(count)
            .IndexOf(method, static (candidate, target) => candidate.IsEqualTo(target));
        if (ordinal >= 0)
        {
            return ordinal;
        }

        throw new InvalidOperationException(
            $"The method '{method.Name}' is not a member of '{method.ContainingType.Name}'.");
    }

    /// <summary>
    /// Returns the source hint name of the wrapper that the generator adds for a kernel class: the encoded path of the
    /// class, so that classes with the same name in different namespaces or types never share a hint name, followed by
    /// <paramref name="extension"/>.
    /// </summary>
    /// <remarks>
    /// Roslyn compares hint names without regard to case, so a class with a namespace, outer type or sibling that differs
    /// from it only in case gets a suffix for its case pattern (<see cref="HintNameCase"/>): <c>N__K.c3.g.cs</c> and
    /// <c>N__k.c1.g.cs</c>. Every other class keeps its plain name. The suffix is added before the name is shortened, so
    /// a long name with its suffix still fits in <see cref="ShortenThreshold"/> characters before the extension.
    /// </remarks>
    public static string GetHintName(INamedTypeSymbol kernelClass, string extension = ".g.cs")
    {
        var path = CuriusNameEncoding.Encode(GetTypePath(kernelClass));
        return Shorten(string.Empty, path + HintNameCase.GetSuffix(kernelClass, path)) + extension;
    }

    /// <summary>Returns <c>__curius_tp_{name}</c>.</summary>
    public static string GetTypeParameterName(ITypeParameterSymbol parameter) =>
        CuriusNameEncoding.TypeParameterPrefix + CuriusNameEncoding.EscapeName(parameter.Name);

    /// <summary>
    /// The C# path of <paramref name="type"/>: namespaces, containing types and the type, including concrete type
    /// arguments when <paramref name="type"/> (or an enclosing type) is a constructed generic type.
    /// </summary>
    public static GlobalNamePath GetTypePath(INamedTypeSymbol type) =>
        new(BuildTypeSegments(type));

    /// <summary>
    /// The C# path of <paramref name="type"/> with its element-type modifiers: <see cref="GetTypePath(INamedTypeSymbol)"/>
    /// of the element type of a pointer or array, followed by <c>*</c> and the ranks.
    /// </summary>
    public static GlobalNamePath GetTypePath(ITypeSymbol type)
    {
        var modifiers = ImmutableArray.CreateBuilder<int>();
        var current = type;
        while (true)
        {
            if (current is IPointerTypeSymbol pointer)
            {
                modifiers.Add(0);
                current = pointer.PointedAtType;
            }
            else if (current is IArrayTypeSymbol array)
            {
                modifiers.Add(array.Rank);
                current = array.ElementType;
            }
            else
            {
                break;
            }
        }

        modifiers.Reverse();
        if (current is IFunctionPointerTypeSymbol)
        {
            // The name grammar has no form for a signature; nothing that names a type can reach one on the device
            throw new InvalidOperationException(
                $"The function pointer type '{current.GetFullyQualifiedCsharpName()}' has no global C++ name.");
        }

        var segments = current is INamedTypeSymbol named
            ? BuildTypeSegments(named)
            : ImmutableArray.Create(new GlobalNameSegment(current.Name));
        return new GlobalNamePath(segments, modifiers.ToImmutable());
    }

    private static ImmutableArray<GlobalNameSegment> BuildTypeSegments(INamedTypeSymbol type)
    {
        var segments = ImmutableArray.CreateBuilder<GlobalNameSegment>();
        for (ISymbol? symbol = type; symbol is not null and not INamespaceSymbol { IsGlobalNamespace: true };
             symbol = symbol.ContainingSymbol)
        {
            if (ExtensionBlocks.IsExtensionBlock(symbol as INamedTypeSymbol))
            {
                // An extension block has no name: its members belong to the class around it
                continue;
            }

            if (symbol is INamedTypeSymbol named)
            {
                var definition = named.OriginalDefinition;
                var fileId = definition.IsFileLocal
                    ? GetFileOrdinal(definition).ToString("x", CultureInfo.InvariantCulture)
                    : null;
                if (IsConstructedSegment(named))
                {
                    var args = ImmutableArray.CreateBuilder<GlobalNamePath>(named.TypeArguments.Length);
                    foreach (var arg in named.TypeArguments)
                    {
                        args.Add(GetTypePath(arg));
                    }

                    segments.Add(new GlobalNameSegment(definition.Name, typeArguments: args.MoveToImmutable(),
                        arity: 0, fileId: fileId, overloadOrdinal: GetCollisionOrdinal(definition)));
                }
                else
                {
                    segments.Add(new GlobalNameSegment(definition.Name, arity: definition.Arity, fileId: fileId,
                        overloadOrdinal: GetCollisionOrdinal(definition)));
                }
            }
            else
            {
                segments.Add(new GlobalNameSegment(symbol.Name));
            }
        }

        segments.Reverse();
        return segments.ToImmutable();
    }

    private static bool IsConstructedSegment(INamedTypeSymbol type)
    {
        if (type.Arity == 0 || type.IsDefinition || type.IsUnboundGenericType || type.TypeArguments.Length == 0)
        {
            return false;
        }

        for (var i = 0; i < type.TypeArguments.Length; i++)
        {
            if (!type.TypeArguments[i].IsEqualTo(type.TypeParameters[i]))
            {
                return true;
            }
        }

        return false;
    }

    // [WHY] Two types with one full name in one output (a struct N.T of the source and the N.T of an extern-aliased
    // reference) would share one C++ name and one include guard, and values would be read through the layout of the
    // other. The type of the source is the one numbered, after the types of the references that declare the same full
    // name, so the ordinal is the number of those and does not depend on the order of the references or on what the
    // kernels use. A referenced type can be numbered itself, in the build of its own assembly: the ordinal is also above
    // every recorded one. A type of metadata keeps the name its assembly recorded (GetTypeName), so only a source type,
    // which has its compilation and its references, is numbered. Nested types and constructed generics follow the
    // segment of their top-level type; a file type has its own identity (_f). -1 when no reference declares the full
    // name.
    private static int GetCollisionOrdinal(INamedTypeSymbol definition)
    {
        if (definition.ContainingSymbol is not INamespaceSymbol ||
            definition.IsFileLocal ||
            definition.ContainingAssembly is not ISourceAssemblySymbol)
        {
            return -1;
        }

        var count = s_collisionOrdinals.GetValue(definition, static type => new StrongBox<int>(
            FindFreeOrdinal(type, ((ISourceAssemblySymbol)type.ContainingAssembly).Compilation))).Value;
        return count > 0 ? count : -1;
    }

    /// <summary>
    /// Whether the C++ name of <paramref name="symbol"/>, a type of the source or a member of one, differs from the
    /// name of every declaration of a reference with the same path: its top-level type is numbered or is a file type.
    /// </summary>
    public static bool HasOwnIdentity(ISymbol symbol)
    {
        var type = symbol as INamedTypeSymbol ?? symbol.ContainingType;
        while (type?.ContainingType is { } outer)
        {
            type = outer;
        }

        return type?.OriginalDefinition is { } definition &&
               (definition.IsFileLocal || GetCollisionOrdinal(definition) >= 0);
    }

    /// <summary>
    /// Whether the types of <paramref name="reference"/> are reachable only through an extern alias. A type of the
    /// source then shares its full name with a type that the source can still use (<c>X::N.T</c> next to <c>N.T</c>);
    /// without an alias the source type hides the other one, as in C#.
    /// </summary>
    public static bool IsAliasedOnly(MetadataReference reference) =>
        !reference.Properties.Aliases.IsDefaultOrEmpty &&
        !reference.Properties.Aliases.Contains(MetadataReferenceProperties.GlobalAlias);

    // The number of distinct types that the references of the compilation declare with the full metadata name of
    // type, or the number after the highest one that their assemblies gave them; 0 when none declares it. Only an
    // extern-aliased assembly counts: the source type hides any other (as in C#), while an aliased one stays reachable
    // next to it, with or without device export records (a plain library has none).
    private static int FindFreeOrdinal(INamedTypeSymbol type, Compilation compilation)
    {
        var name = type.ContainingNamespace.IsGlobalNamespace
            ? type.MetadataName
            : type.ContainingNamespace.ToDisplayString() + "." + type.MetadataName;
        var found = new List<INamedTypeSymbol>();
        foreach (var reference in compilation.References)
        {
            if (!IsAliasedOnly(reference) ||
                compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly ||
                assembly.GetTypeByMetadataName(name) is not { } candidate)
            {
                continue;
            }

            var isNew = true;
            foreach (var other in found)
            {
                if (other.IsEqualTo(candidate))
                {
                    isNew = false;
                    break;
                }
            }

            if (isNew)
            {
                found.Add(candidate);
            }
        }

        var ordinal = found.Count;
        foreach (var candidate in found)
        {
            ordinal = Math.Max(ordinal, FindRecordedOrdinal(candidate) + 1);
        }

        return ordinal;
    }

    // The ordinal that the assembly of a top-level type of metadata gave it, or -1. The type may have no record of its
    // own (a static class, a generic definition), so it is read from the name of any record under the type
    private static int FindRecordedOrdinal(INamedTypeSymbol type)
    {
        var path = GetTypePath(type).Segments;
        foreach (var imported in DeviceExportTable.ForAssembly(type.ContainingAssembly).Records)
        {
            if (CuriusNameEncoding.TryDecodePath(GetRecordedPath(imported.Record), out var recorded) &&
                recorded is not null &&
                StartsWith(recorded.Segments, path) &&
                recorded.Segments[path.Count - 1].OverloadOrdinal is >= 0 and var ordinal)
            {
                return ordinal;
            }
        }

        return -1;
    }

    // Whether the first segments of recorded name the type of path; a constructed type (T<int>) names its definition
    private static bool StartsWith(IReadOnlyList<GlobalNameSegment> recorded, IReadOnlyList<GlobalNameSegment> path)
    {
        if (recorded.Count < path.Count)
        {
            return false;
        }

        for (var i = 0; i < path.Count; i++)
        {
            var arity = recorded[i].TypeArguments.Count > 0 ? recorded[i].TypeArguments.Count : recorded[i].Arity;
            if (!string.Equals(recorded[i].Name, path[i].Name, StringComparison.Ordinal) || arity != path[i].Arity)
            {
                return false;
            }
        }

        return true;
    }

    // The encoded path in the recorded name: the full one when it was shortened, without the prefix of its kind
    private static string GetRecordedPath(DeviceExportRecord record)
    {
        var full = record.Names.CppFullName.Length > 0 ? record.Names.CppFullName : record.Names.CppName;
        var prefix = record.Kind == DeviceExportRecord.StructKind
            ? CuriusNameEncoding.TypePrefix
            : CuriusNameEncoding.FunctionPrefix;
        return full.StartsWith(prefix, StringComparison.Ordinal) ? full[prefix.Length..] : full;
    }

    // [WHY] A file type is identified by its position among the file types with the same name and arity, ordered by
    // file path and then declaration position. Paths only order the candidates and never reach the name, so the name
    // does not depend on the machine; adding an unrelated file does not change it either.
    private static int GetFileOrdinal(INamedTypeSymbol type)
    {
        if (type.ContainingSymbol is not INamespaceOrTypeSymbol container)
        {
            return 0;
        }

        var members = container.GetTypeMembers(type.Name, type.Arity);
        var candidates = new INamedTypeSymbol[members.Length];
        var count = 0;
        foreach (var member in members)
        {
            if (member.IsFileLocal)
            {
                candidates[count++] = member;
            }
        }

        Array.Sort<INamedTypeSymbol>(candidates, 0, count, DeclarationOrderComparer.Instance);
        var ordinal = candidates
            .AsStackEnumerable()
            .Take(count)
            .IndexOf(type, static (candidate, target) => candidate.IsEqualTo(target));
        if (ordinal >= 0)
        {
            return ordinal;
        }

        throw new InvalidOperationException(
            $"The file type '{type.Name}' in '{DeclarationOrderComparer.GetFirstLocation(type).SourceTree?.FilePath}' is not a member of its containing symbol.");
    }

    // Orders declarations by file path, then by position in the file.
    private sealed class DeclarationOrderComparer : IComparer<ISymbol>
    {
        public static readonly DeclarationOrderComparer Instance = new();

        public int Compare(ISymbol? x, ISymbol? y)
        {
            var left = GetFirstLocation(x);
            var right = GetFirstLocation(y);
            var byPath = ComparePaths(left.SourceTree?.FilePath ?? string.Empty, right.SourceTree?.FilePath ?? string.Empty);
            return byPath != 0 ? byPath : left.SourceSpan.Start.CompareTo(right.SourceSpan.Start);
        }

        // Ordinal, with '\' read as '/' so that Windows and WSL builds order the same files the same way.
        private static int ComparePaths(string x, string y)
        {
            var length = Math.Min(x.Length, y.Length);
            for (var i = 0; i < length; i++)
            {
                var difference = Normalize(x[i]).CompareTo(Normalize(y[i]));
                if (difference != 0)
                {
                    return difference;
                }
            }

            return x.Length.CompareTo(y.Length);
        }

        private static char Normalize(char c) => c == '\\' ? '/' : c;

        public static Location GetFirstLocation(ISymbol? symbol) =>
            symbol is { Locations.Length: > 0 } ? symbol.Locations[0] : Location.None;
    }

    /// <summary>
    /// Returns <paramref name="prefix"/> + <paramref name="body"/>, or, when that exceeds <see cref="ShortenThreshold"/>,
    /// its head followed by <c>_h</c> and a 10-digit FNV-1a 64 hash of the whole name.
    /// </summary>
    /// <exception cref="InvalidOperationException">Two different names shorten to the same name.</exception>
    public static string Shorten(string prefix, string body)
    {
        var full = prefix + body;
        if (full.Length <= ShortenThreshold)
        {
            return full;
        }

        var headLength = ShortenThreshold - HashMarker.Length - HashLength;
        while (headLength > prefix.Length && full[headLength - 1] == '_')
        {
            headLength--;
        }

        var shortened = full[..headLength] + HashMarker + HashHelper.ComputeFnv1A64ShortHash(full);

        var recorded = s_shortenedNames.GetOrAdd(shortened, full);
        if (!string.Equals(recorded, full, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The C++ names '{recorded}' and '{full}' both shorten to '{shortened}'.");
        }

        return shortened;
    }
}
