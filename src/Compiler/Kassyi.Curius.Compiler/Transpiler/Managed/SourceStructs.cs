namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// What the struct declarations of a compilation say before any name is bound: whether the managed rewrite of a use of a
/// struct member can apply at all.
/// </summary>
/// <remarks>
/// [WHY] The managed path asks about every name and every expression of every body, and most projects declare no struct
/// that such a rewrite is for. These answers come from the declarations alone, once per compilation, and spare the
/// binding of each node.
/// </remarks>
internal static class SourceStructs
{
    // [WHY] A tree is shared by the compilations derived from one another, so each is walked once
    private static readonly ConditionalWeakTable<SyntaxTree, TreeStructs> s_trees = new();

    private static readonly ConditionalWeakTable<Compilation, CompilationStructs> s_compilations = new();

    /// <summary>
    /// Whether a struct declared in <paramref name="compilation"/> has an instance property called
    /// <paramref name="name"/> with an accessor body. The managed path copies no other property
    /// (<see cref="ManagedMemberCopies.FindPropertyCopyName"/>).
    /// </summary>
    public static bool HasPropertyWithBody(string name, Compilation compilation) =>
        Get(compilation).PropertyNames.Contains(name);

    /// <summary>
    /// Whether <paramref name="compilation"/> declares a generic struct that holds a <c>SharedMemory&lt;T&gt;</c>
    /// creation (<see cref="ManagedTypeKeyedMembers.DeclaresSharedMemoryInStruct"/>). Without one, no use enters a
    /// type-key scope.
    /// </summary>
    public static bool HasTypeKeyedStruct(Compilation compilation) => Get(compilation).HasTypeKeyedStruct;

    private static CompilationStructs Get(Compilation compilation) =>
        s_compilations.GetValue(compilation, static c => Read(c));

    private static CompilationStructs Read(Compilation compilation)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var hasTypeKeyedStruct = false;
        foreach (var tree in compilation.SyntaxTrees)
        {
            var structs = s_trees.GetValue(tree, static t => Read(t));
            names.UnionWith(structs.PropertyNames);
            hasTypeKeyedStruct = hasTypeKeyedStruct || DeclaresTypeKeyedStruct(structs.GenericCreators, compilation);
        }

        return new CompilationStructs(names, hasTypeKeyedStruct);
    }

    private static bool DeclaresTypeKeyedStruct(ImmutableArray<TypeDeclarationSyntax> declarations,
        Compilation compilation)
    {
        foreach (var declaration in declarations)
        {
            if (compilation.GetCachedSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration) is
                    INamedTypeSymbol type &&
                ManagedTypeKeyedMembers.DeclaresSharedMemoryInStruct(type, compilation))
            {
                return true;
            }
        }

        return false;
    }

    private static TreeStructs Read(SyntaxTree tree)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var creators = ImmutableArray.CreateBuilder<TypeDeclarationSyntax>();
        foreach (var node in tree.GetRoot().DescendantNodes(static node =>
                     node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax))
        {
            if (node is PropertyDeclarationSyntax { Parent: TypeDeclarationSyntax holder } property &&
                IsStruct(holder) && HasAccessorBody(property))
            {
                names.Add(property.Identifier.ValueText);
            }
            else if (node is TypeDeclarationSyntax type && IsStruct(type) && IsGenericOrInGeneric(type) && CreatesObject(type))
            {
                creators.Add(type);
            }
        }

        return new TreeStructs(names, creators.ToImmutable());
    }

    private static bool IsStruct(TypeDeclarationSyntax type) =>
        type.Kind() is SyntaxKind.StructDeclaration or SyntaxKind.RecordStructDeclaration;

    /// <summary>Whether <paramref name="type"/> or a type that contains it declares type parameters.</summary>
    public static bool IsGenericOrInGeneric(TypeDeclarationSyntax type)
    {
        for (SyntaxNode? current = type; current is not null; current = current.Parent)
        {
            if (current is TypeDeclarationSyntax { TypeParameterList: not null })
            {
                return true;
            }
        }

        return false;
    }

    private static bool CreatesObject(TypeDeclarationSyntax type) =>
        type.DescendantNodes()
            .AsStackEnumerable()
            .Any(static node => node is BaseObjectCreationExpressionSyntax);

    private static bool HasAccessorBody(PropertyDeclarationSyntax property) =>
        property.ExpressionBody is not null ||
        (property.AccessorList is { } list && list.Accessors
            .AsStackEnumerable()
            .Any(static accessor => accessor.Body is not null || accessor.ExpressionBody is not null));

    // The declarations belong to the tree that keys them, so the entry keeps nothing else alive
    private sealed class TreeStructs(HashSet<string> propertyNames, ImmutableArray<TypeDeclarationSyntax> genericCreators)
    {
        public HashSet<string> PropertyNames { get; } = propertyNames;
        public ImmutableArray<TypeDeclarationSyntax> GenericCreators { get; } = genericCreators;
    }

    private sealed class CompilationStructs(HashSet<string> propertyNames, bool hasTypeKeyedStruct)
    {
        public HashSet<string> PropertyNames { get; } = propertyNames;
        public bool HasTypeKeyedStruct { get; } = hasTypeKeyedStruct;
    }
}
