namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The syntax that runs when a function is called, for <see cref="DeviceFunctionEffects"/>.
/// </summary>
internal static class DeviceFunctionBodies
{
    // The syntax that runs when the function is called: the body of a method or accessor, or the body and constructor
    // initializer of a constructor together with the instance member initializers of its struct
    // Only syntax of the compilation counts: a function of another assembly has none here, also when an IDE gives its
    // declaration through a referenced compilation
    internal static bool TryGet(IMethodSymbol method, Compilation compilation, out ImmutableArray<SyntaxNode> bodies)
    {
        if (IsDefaultStructConstructor(method))
        {
            bodies = default;
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<SyntaxNode>();
        if (method.MethodKind == MethodKind.Constructor && method.ContainingType is { TypeKind: TypeKind.Struct } type &&
            !DeviceExportTable.IsOutside(type, compilation))
        {
            AddStructInstanceInitializers(type, compilation, builder);

            if (method.TryGetDeclaringSyntax<ConstructorDeclarationSyntax>(out var constructor))
            {
                AddNonNull(builder, constructor.Initializer);
                AddNonNull(builder, (SyntaxNode?)constructor.Body ?? constructor.ExpressionBody);
            }

            bodies = builder.ToImmutable();
            return true;
        }

        if (method.TryGetDeclaringSyntax<SyntaxNode>(out var syntax) && compilation.ContainsSyntaxTree(syntax.SyntaxTree) &&
            IsFunctionWithBody(method, syntax))
        {
            AddNonNull(builder, GetBody(syntax));
            bodies = builder.ToImmutable();
            return bodies.Length > 0;
        }

        bodies = default;
        return false;
    }

    /// <summary>
    /// The block or expression body of <paramref name="declaration"/>, the declaring syntax of a method, an accessor or a
    /// local function, or <see langword="null"/>.
    /// </summary>
    internal static SyntaxNode? GetBody(SyntaxNode declaration) => declaration switch
    {
        LocalFunctionStatementSyntax local => (SyntaxNode?)local.Body ?? local.ExpressionBody,
        BaseMethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody,
        AccessorDeclarationSyntax accessor => (SyntaxNode?)accessor.Body ?? accessor.ExpressionBody,
        ArrowExpressionClauseSyntax arrow => arrow,
        _ => null
    };

    /// <summary>
    /// The operations of the syntax that runs when <paramref name="method"/> is called; <see langword="false"/> when the
    /// compilation does not have it, or when it names other parameters (<see cref="NamesOtherParameters"/>).
    /// </summary>
    internal static bool TryGetOperations(IMethodSymbol method, Compilation compilation,
        out ImmutableArray<IOperation> roots)
    {
        roots = ImmutableArray<IOperation>.Empty;
        if (NamesOtherParameters(method) || !TryGet(method, compilation, out var bodies))
        {
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<IOperation>(bodies.Length);
        foreach (var body in bodies)
        {
            var syntax = body is ArrowExpressionClauseSyntax arrow ? arrow.Expression : body;
            if (compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is not { } root)
            {
                return false;
            }

            builder.Add(root);
        }

        roots = builder.ToImmutable();
        return true;
    }

    /// <summary>The definition of <paramref name="method"/> whose parameters its body names.</summary>
    /// <remarks>
    /// [WHY] The parts of a partial method have parameters of their own, and the body names those of its part. So does a
    /// static member of an extension block and the method that a call through the class around the block names. That of
    /// an instance member takes the receiver first, so its parameters do not line up: it stays as it is, and
    /// <see cref="NamesOtherParameters"/> tells it.
    /// </remarks>
    internal static IMethodSymbol GetMethodWithBody(IMethodSymbol method)
    {
        var definition = (method.ReducedFrom ?? method).OriginalDefinition;
        var declared = ExtensionBlocks.GetDeclaredMember(definition);
        definition = declared.IsStatic ? declared : definition;
        return definition.PartialImplementationPart ?? definition;
    }

    /// <summary>
    /// Whether the body of <paramref name="definition"/> (<see cref="GetMethodWithBody"/>) names other parameters than
    /// those of the symbol, so that no search of the body finds a use of them.
    /// </summary>
    internal static bool NamesOtherParameters(IMethodSymbol definition) =>
        !SymbolEqualityComparer.Default.Equals(ExtensionBlocks.GetDeclaredMember(definition), definition);

    // A [GpuDeviceFunction], a member of a struct that Curius defines on the device, or a local function
    private static bool IsFunctionWithBody(IMethodSymbol method, SyntaxNode syntax) =>
        (syntax is LocalFunctionStatementSyntax && method.MethodKind == MethodKind.LocalFunction) ||
        (syntax is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or ArrowExpressionClauseSyntax &&
         (method.HasDeviceFunctionAttribute() ||
          (method.ContainingType is { } type && EmittedUserTypes.IsEmittedUserType(type))));

    internal static void AddStructInstanceInitializers(INamedTypeSymbol type, Compilation compilation,
        ImmutableArray<SyntaxNode>.Builder builder)
    {
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is TypeDeclarationSyntax declaration &&
                compilation.ContainsSyntaxTree(declaration.SyntaxTree))
            {
                AddInstanceInitializers(declaration, builder);
            }
        }
    }

    private static void AddInstanceInitializers(TypeDeclarationSyntax declaration,
        ImmutableArray<SyntaxNode>.Builder bodies)
    {
        foreach (var member in declaration.Members)
        {
            switch (member)
            {
                case FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                                                       !field.Modifiers.Any(SyntaxKind.ConstKeyword):
                    foreach (var variable in field.Declaration.Variables)
                    {
                        AddNonNull(bodies, variable.Initializer);
                    }

                    break;
                case EventFieldDeclarationSyntax raised when !raised.Modifiers.Any(SyntaxKind.StaticKeyword):
                    foreach (var variable in raised.Declaration.Variables)
                    {
                        AddNonNull(bodies, variable.Initializer);
                    }

                    break;
                case PropertyDeclarationSyntax property when !property.Modifiers.Any(SyntaxKind.StaticKeyword):
                    AddNonNull(bodies, property.Initializer);
                    break;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="method"/> is the implicit parameterless constructor of a value type, which
    /// zero-initializes (<c>default(T)</c>) and runs no field/property initializers or body.
    /// </summary>
    internal static bool IsDefaultStructConstructor(IMethodSymbol method) =>
        method is { IsImplicitlyDeclared: true, Parameters.Length: 0, MethodKind: MethodKind.Constructor } &&
        method.ContainingType.IsValueType;

    private static void AddNonNull(ImmutableArray<SyntaxNode>.Builder builder, SyntaxNode? node)
    {
        if (node != null)
        {
            builder.Add(node);
        }
    }
}
