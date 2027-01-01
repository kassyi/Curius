namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The nested classes of a type with static initialization that hold the managed versions and stack forms of its static
/// methods, with their race site tables and accessor stubs: one class per declared accessibility,
/// <c>__curius_holder_&lt;accessibility&gt;</c>, which carries the accessibility of the method while the copy inside is
/// <c>public</c>. The copies of any other type are members of the type itself.
/// </summary>
/// <remarks>
/// [WHY] A worker thread of the managed stack model that ran a member of the user's type could wait for the
/// initialization of the type, and a launch from the static constructor or a static initializer of the type waits for
/// the workers (ECMA-335 II.10.5.3.3, #2849). A holder has no static constructor, and a copy reads no static field of
/// the user's type (CURI0065), so running a copy and reading its race site table do not start the initialization of the
/// user's type. The code of the type calls the copies in the holder. When the type has an explicit static constructor,
/// the code of other types calls them through forwarding methods of the type, which start its initialization where the
/// user's methods would (ECMA-335 II.10.5.3.1), so the copies do not move it. What a copy calls still may start an
/// initialization: a function without a copy of a type with a static constructor, the user's type included, and an
/// instance method of a struct. A static class cannot have a protected member (CS1057), so the accessibility of the
/// method goes to the class: the copy stays exactly as accessible as the method.
/// <para>
/// The declaring type of a member of an extension block is the class around the block, which holds the member and its
/// copies in emitted code (<see cref="ExtensionBlocks.GetHostType(IMethodSymbol)"/>): the block itself has neither a
/// static constructor nor the copies.
/// </para>
/// </remarks>
internal static class ManagedHolder
{
    /// <summary>
    /// Whether the copies of <paramref name="method"/>, a method of this compilation, go into a holder: those of a
    /// static method of a type that runs code to initialize itself (a static constructor or an initializer of a static
    /// member). Not for a type that is, or is nested in, an interface with an <c>in</c> or <c>out</c> type parameter,
    /// which cannot declare a class (CS8427).
    /// </summary>
    public static bool IsHeld(IMethodSymbol method)
    {
        var declaringType = ExtensionBlocks.GetHostType(method);
        // Roslyn gives a type of source a static constructor for its initializers as well, an implicitly declared one
        if (!method.IsStatic || declaringType.StaticConstructors.IsEmpty)
        {
            return false;
        }

        for (var type = declaringType; type is not null; type = type.ContainingType)
        {
            if (type.TypeKind == TypeKind.Interface &&
                type.TypeParameters
                    .AsStackEnumerable()
                    .Any(static parameter => parameter.Variance != VarianceKind.None))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether code of <paramref name="within"/> calls the target of <paramref name="method"/> for
    /// <paramref name="prefix"/> in its holder instead of the declaring type: the managed version and the stack form of
    /// a held method (<see cref="IsHeld"/>), unless the declaring type has an explicit static constructor and
    /// <paramref name="within"/> is another type, which calls the forwarding method of the declaring type
    /// (<see cref="HasForwarder"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] Roslyn does not import the private static constructor of a type of a referenced assembly, so for such a
    /// type the members that its assembly emitted decide: the declaring type has one with the name of the copy, the
    /// copy itself or the forwarding method, exactly when callers must name it there.
    /// </remarks>
    public static bool Holds(IMethodSymbol method, string? prefix, INamedTypeSymbol? within)
    {
        if (!method.IsStatic ||
            !(string.Equals(prefix, CuriusInternalNames.ManagedVersion.MethodPrefix, StringComparison.Ordinal) ||
              string.Equals(prefix, CuriusInternalNames.StackModel.MethodPrefix, StringComparison.Ordinal)))
        {
            return false;
        }

        var type = ExtensionBlocks.GetHostType(method);
        var caller = within is null ? null : ExtensionBlocks.GetHostType(within);
        // The syntax does not tell a type of another assembly: a project reference in an IDE is a compilation, whose
        // types have declarations and whose generated tables look like static initializers of the user
        var isImported = caller is null
            ? type.DeclaringSyntaxReferences.IsEmpty
            : !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, caller.ContainingAssembly);
        return isImported
            ? type.GetMembers(ManagedRouting.GetMemberName(method, prefix)).IsEmpty
            : IsHeld(method) &&
              (SymbolEqualityComparer.Default.Equals(type, caller) ||
               !HasStaticConstructor(type));
    }

    /// <summary>
    /// Whether the declaring type of the static method <paramref name="method"/> keeps a forwarding method with the
    /// name of each copy, which calls the copy in the holder: the type has an explicit static constructor, which a call
    /// from another type must start as a call of the user's method does (ECMA-335 II.10.5.3.1).
    /// </summary>
    public static bool HasForwarder(IMethodSymbol method) =>
        IsHeld(method) && HasStaticConstructor(ExtensionBlocks.GetHostType(method));

    // Whether the type declares a static constructor, so that the runtime initializes it before the first call of one of
    // its static methods (it is not beforefieldinit)
    private static bool HasStaticConstructor(INamedTypeSymbol type) =>
        type.StaticConstructors
            .AsStackEnumerable()
            .Any(static constructor => !constructor.IsImplicitlyDeclared);

    /// <summary>
    /// Whether the declaring type of <paramref name="method"/> may inherit a holder that its own one hides (CS0108): a
    /// class with a base class, or an interface with a base interface.
    /// </summary>
    public static bool MayHideInherited(IMethodSymbol method) =>
        ExtensionBlocks.GetHostType(method) is { TypeKind: TypeKind.Interface } type
            ? !type.Interfaces.IsEmpty
            : ExtensionBlocks.GetHostType(method) is
                { TypeKind: TypeKind.Class, BaseType.SpecialType: not SpecialType.System_Object };

    /// <summary>The name of the holder of the copies of <paramref name="method"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown for a method without a declared accessibility.</exception>
    public static string GetName(IMethodSymbol method) =>
        CuriusInternalNames.ManagedVersion.HolderPrefix + method.DeclaredAccessibility switch
        {
            Accessibility.Public => "public",
            Accessibility.ProtectedOrInternal => "protectedinternal",
            Accessibility.Internal => "internal",
            Accessibility.Protected => "protected",
            Accessibility.ProtectedAndInternal => "privateprotected",
            Accessibility.Private => "private",
            var other => throw new ArgumentOutOfRangeException(nameof(method), other,
                "A managed copy is made only of a method with a declared accessibility.")
        };

    /// <summary>
    /// The declaration of the holder of the copies of <paramref name="method"/>:
    /// <c>&lt;accessibility&gt; static partial class __curius_holder_&lt;accessibility&gt;</c>.
    /// </summary>
    public static string GetDeclaration(IMethodSymbol method) =>
        GeneratedMemberAccessibility.ToKeyword(method.DeclaredAccessibility) + " static partial class " +
        GetName(method);
}
