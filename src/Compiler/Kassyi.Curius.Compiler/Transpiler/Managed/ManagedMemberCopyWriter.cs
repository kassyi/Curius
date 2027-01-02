using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the copies of the struct members that a body reaches (<see cref="ManagedMemberCopies"/>), each with the nested
/// type through which C# runs it: a disposer for a <c>using</c>, and a key or an <c>IComparer&lt;T&gt;</c> for a
/// <c>Sort</c>.
/// </summary>
/// <remarks>
/// [WHY] The copies are members of the user's own partial struct, so they read its private fields and properties with
/// the meaning that C# gives them there (a readonly field, a field-backed property, <c>this</c>), and no value is
/// copied to reach them.
/// </remarks>
internal static class ManagedMemberCopyWriter
{
    /// <summary>The method of a disposer that gives a variable to be read only: <c>ref readonly S AsReadOnly(in S)</c>.</summary>
    public const string AsReadOnly = "AsReadOnly";

    /// <summary>
    /// The method of a key type that gives the user's keys as that type: <c>Span&lt;K&gt; Wrap(Span&lt;S&gt;)</c>.
    /// </summary>
    public const string Wrap = "Wrap";

    // [WHY] The user's own #pragma or project setting silences a warning where the member is declared, and the copy
    // repeats what it warns about (an obsolete type, a member without XML comments). The line is written before each
    // member, because the #pragma warning restore of a copied body ends the one before it
    private const string DisableWarnings = "#pragma warning disable";

    private static readonly PerCompilationSymbolCache<ISymbol, ManagedMemberCopy> s_copies = new();

    /// <summary>
    /// The copies that the body of the kernel or device function <paramref name="method"/> runs, directly or through
    /// other copies, in the order of their first use.
    /// </summary>
    public static EquatableArray<ManagedMemberCopy> Collect(IMethodSymbol method, Compilation compilation)
    {
        var copies = ImmutableArray.CreateBuilder<ManagedMemberCopy>();
        AddReached(method, compilation, copies, new HashSet<ISymbol>(SymbolEqualityComparer.Default));
        return ToArray(copies);
    }

    /// <summary>
    /// The copies of the members of <paramref name="type"/> that C# itself runs, for a struct that another assembly can
    /// use although no device code of this one does.
    /// </summary>
    public static EquatableArray<ManagedMemberCopy> CollectOf(INamedTypeSymbol type, Compilation compilation)
    {
        var copies = ImmutableArray.CreateBuilder<ManagedMemberCopy>();
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var member in type.OriginalDefinition.GetMembers())
        {
            if (member is IMethodSymbol method && ManagedMemberCopies.IsRunByUsingOrSort(method, compilation))
            {
                AddCopy(method, compilation, copies, visited);
            }
        }

        return ToArray(copies);
    }

    private static EquatableArray<ManagedMemberCopy> ToArray(ImmutableArray<ManagedMemberCopy>.Builder copies) =>
        copies.Count == 0 ? default : copies.ToImmutable().AsEquatableArray();

    private static void AddReached(IMethodSymbol method, Compilation compilation,
        ImmutableArray<ManagedMemberCopy>.Builder copies, HashSet<ISymbol> visited)
    {
        foreach (var use in ManagedMemberCopies.GetUses(method, compilation))
        {
            if (use.Kind is ManagedMemberUseKind.Using or ManagedMemberUseKind.Sort or ManagedMemberUseKind.Property)
            {
                AddCopy(use.Definition, compilation, copies, visited);
            }
        }
    }

    private static void AddCopy(IMethodSymbol definition, Compilation compilation,
        ImmutableArray<ManagedMemberCopy>.Builder copies, HashSet<ISymbol> visited)
    {
        var member = definition.AssociatedSymbol ?? definition;
        if (DeviceExportTable.IsOutside(member, compilation) ||
            !ManagedMemberCopies.HasCopy(definition, compilation) ||
            !visited.Add(member))
        {
            return;
        }

        var written = s_copies.For(compilation);
        if (!written.TryGetValue(member, out var copy))
        {
            copy = written.GetOrAdd(member, new ManagedMemberCopy(
                HostClassHeader.Create(definition.ContainingType, compilation),
                member.GetDocumentationCommentId() ?? member.ToDisplayString(),
                Write(definition, compilation)));
        }

        copies.Add(copy);
        if (member is not IPropertySymbol property)
        {
            AddReached(definition, compilation, copies, visited);
            return;
        }

        if (property.GetMethod is { } getter)
        {
            AddReached(getter, compilation, copies, visited);
        }

        if (property.SetMethod is { } setter)
        {
            AddReached(setter, compilation, copies, visited);
        }
    }

    private static string Write(IMethodSymbol definition, Compilation compilation)
    {
        if (definition.AssociatedSymbol is IPropertySymbol property)
        {
            using var propertyWriter = new SourceWriter();
            propertyWriter.AppendLine(DisableWarnings);
            propertyWriter.Append(ManagedCSharpTranspiler.GenerateManagedProperty(property,
                ManagedMemberCopies.PropertyPrefix + property.Name, compilation));
            return propertyWriter.ToString();
        }

        if (!(definition.PartialImplementationPart ?? definition)
                .TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration))
        {
            throw new InvalidOperationException($"'{definition}' has a managed copy but no declaration.");
        }

        using var writer = new SourceWriter();
        // The generator writes the managed version of a device function with the function
        if (!definition.HasDeviceFunctionAttribute())
        {
            writer.AppendLine(DisableWarnings);
            writer.Append(ManagedCSharpTranspiler.GenerateMemberCopy(MethodEmissionPlan.Create(declaration,
                compilation.GetCachedSemanticModel(declaration.SyntaxTree), isKernel: false)));
        }

        var copy = GlobalCppNames.GetKernelDerivedName(CuriusInternalNames.ManagedVersion.MethodPrefix, definition);
        var type = definition.ContainingType.GetFullyQualifiedCsharpName();
        writer.AppendLine(DisableWarnings);
        writer.AppendLine(ManagedStateMachineEmitter.EditorBrowsableNever);
        // A comparison returns an int. A Dispose may have parameters with default values, which the copy has as well
        if (definition.ReturnsVoid)
        {
            WriteDisposer(writer, definition, type, copy);
        }
        else if (definition.Parameters.Length == 1)
        {
            WriteKey(writer, definition, type, copy);
        }
        else
        {
            WriteComparer(writer, definition, type, copy);
        }

        return writer.ToString();
    }

    // public ref struct <disposer>
    // {
    //     private ref <S> _value;
    //     public <disposer>(ref <S> value) { _value = ref value; }
    //     public void Dispose() => _value.<copy>();
    //     public static ref readonly <S> AsReadOnly(in <S> value) => ref value;
    // }
    // and for a ref struct: private readonly <S>* _value; public <disposer>(scoped ref <S> value) { ... }
    // [WHY] A ref field cannot refer to a ref struct (CS9050). The variable is a local that no lambda captures, so it
    // stays where it is for as long as the disposer lives, and a pointer to it is valid. The garbage collector finds
    // what the variable refers to through the variable
    private static void WriteDisposer(SourceWriter writer, IMethodSymbol dispose, string type, string copy)
    {
        var name = ManagedMemberCopies.GetHelperName(ManagedMemberCopies.DisposerPrefix, dispose);
        var isRefStruct = dispose.ContainingType.IsRefLikeType;
        writer.AppendLine($"public {(isRefStruct ? "unsafe " : "")}ref struct {name}");
        using (writer.Scope())
        {
            if (isRefStruct)
            {
                writer.AppendLine($"private readonly {type}* _value;");
                writer.AppendLine(
                    $"public {name}(scoped ref {type} value) {{ fixed ({type}* p = &value) {{ _value = p; }} }}");
            }
            else
            {
                writer.AppendLine($"private ref {type} _value;");
                writer.AppendLine($"public {name}(ref {type} value) {{ _value = ref value; }}");
            }

            writer.AppendLine($"public void Dispose() => _value{(isRefStruct ? "->" : ".")}{copy}();");
            writer.AppendLine($"public static ref readonly {type} {AsReadOnly}(in {type} value) => ref value;");
        }

        writer.AppendLine();
    }

    // public struct <key> : IComparable<<key>>
    // {
    //     private <S> _value;
    //     int IComparable<<key>>.CompareTo(<key> other) => _value.<copy>(other._value);
    //     public static Span<<key>> Wrap(Span<<S>> keys) =>
    //         MemoryMarshal.CreateSpan(ref Unsafe.As<<S>, <key>>(ref MemoryMarshal.GetReference(keys)), keys.Length);
    // }
    // [WHY] The keys are sorted as another type and not with an IComparer<S>: Sort calls CompareTo on the elements
    // themselves, so what CompareTo writes to 'this' stays in them, and its loops with a comparer compare in another
    // order, which leaves equal keys in other places. A struct of one field has the layout of that field
    private static void WriteKey(SourceWriter writer, IMethodSymbol compareTo, string type, string copy)
    {
        var name = ManagedMemberCopies.GetHelperName(ManagedMemberCopies.KeyPrefix, compareTo);
        const string marshal = "global::System.Runtime.InteropServices.MemoryMarshal";
        writer.AppendLine($"public struct {name} : global::System.IComparable<{name}>");
        using (writer.Scope())
        {
            writer.AppendLine($"private {type} _value;");
            writer.AppendLine(
                $"int global::System.IComparable<{name}>.CompareTo({name} other) => _value.{copy}(other._value);");
            writer.AppendLine($"public static global::System.Span<{name}> " +
                              $"{Wrap}(global::System.Span<{type}> keys) => " +
                              $"{marshal}.CreateSpan(ref " +
                              $"global::System.Runtime.CompilerServices.Unsafe.As<{type}, {name}>(" +
                              $"ref {marshal}.GetReference(keys)), keys.Length);");
        }

        writer.AppendLine();
    }

    // [WHY] The interface member is implemented explicitly: a public method of a less accessible key type is an error
    // (CS0051)
    // public struct <comparer> : IComparer<<K>>
    // {
    //     private <S> _value;
    //     public <comparer>(<S> value) { _value = value; }
    //     int IComparer<<K>>.Compare(<K> x, <K> y) => _value.<copy>(x, y);
    // }
    private static void WriteComparer(SourceWriter writer, IMethodSymbol compare, string type, string copy)
    {
        var name = ManagedMemberCopies.GetHelperName(ManagedMemberCopies.ComparerPrefix, compare);
        using var keyWriter = new SourceWriter();
        keyWriter.AppendCsharpTypeName(compare.Parameters[0].Type);
        var key = keyWriter.ToString();
        var comparer = $"global::System.Collections.Generic.IComparer<{key}>";
        writer.AppendLine($"public struct {name} : {comparer}");
        using (writer.Scope())
        {
            writer.AppendLine($"private {type} _value;");
            writer.AppendLine($"public {name}({type} value) {{ _value = value; }}");
            writer.AppendLine($"int {comparer}.Compare({key} x, {key} y) => _value.{copy}(x, y);");
        }

        writer.AppendLine();
    }
}
