namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Finds the members of user structs that need a managed copy (<see cref="ManagedMemberKinds"/>), and the members that a
/// body reaches through a <c>using</c> or an explicit call (#1073).
/// </summary>
/// <remarks>
/// The managed path runs a struct member as the user's own C# method, which no generated code is part of; a member
/// whose body holds an operator macro would throw <c>GpuOnlyException</c> there. This is the question
/// <see cref="ManagedVersionAnalysis"/> answers for the device functions, asked of the members that are not device
/// functions.
/// </remarks>
internal static class ManagedMemberAnalysis
{
    // Only the queried member is cached, as in ManagedVersionAnalysis: a walk that stops at a visited member would record
    // a wrong answer for the members inside a cycle
    private static readonly PerCompilationSymbolCache<IMethodSymbol, ManagedCopyNeed> s_needs = new();

    // The members being asked about on this thread: a member that calls a device function that uses it again is not
    // asked about twice
    [ThreadStatic]
    private static HashSet<IMethodSymbol>? t_inProgress;

    /// <summary>
    /// How much the managed path needs a copy of <paramref name="member"/>: <see cref="ManagedCopyNeed.Required"/> when
    /// its body holds an operator macro, a float or double StackLinq Sum or Gpu.InlinePtx, or calls a device function or
    /// a member that needs a copy; <see cref="ManagedCopyNeed.Improves"/> when only an integer division does. A member
    /// without a body in the compilation needs none.
    /// </summary>
    public static ManagedCopyNeed NeedOf(IMethodSymbol member, Compilation compilation)
    {
        var definition = member.OriginalDefinition;
        if (ManagedMemberKinds.Classify(definition) == ManagedMemberKind.None)
        {
            return ManagedCopyNeed.None;
        }

        var cache = s_needs.For(compilation);
        if (cache.TryGetValue(definition, out var known))
        {
            return known;
        }

        var inProgress = t_inProgress ??= new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        if (!inProgress.Add(definition))
        {
            return ManagedCopyNeed.None;
        }

        try
        {
            var need = Compute(definition, compilation);

            // [WHY] An answer found while another member is being asked about may lack what that member holds, when the
            // two call each other: only the answer to the question that was asked is kept
            if (inProgress.Count == 1)
            {
                cache.TryAdd(definition, need);
            }

            return need;
        }
        finally
        {
            inProgress.Remove(definition);
        }
    }

    /// <summary>
    /// The members that the body of <paramref name="body"/> runs through a <c>using</c> statement, a <c>using</c>
    /// declaration or a call of <c>Dispose</c>, as written (a copy of a member of the user's struct, see
    /// <see cref="ManagedMemberKinds.Classify"/>), with repeats.
    /// </summary>
    internal static IEnumerable<IMethodSymbol> GetReachedMembers(SyntaxNode body, SemanticModel semanticModel)
    {
        foreach (var node in body.DescendantNodes())
        {
            var member = GetReachedMember(node, semanticModel);
            if (member is not null)
            {
                yield return member;
            }
        }
    }

    /// <summary>
    /// The member that <paramref name="node"/> (a <c>using</c> statement or declaration, or a call of
    /// <c>Dispose</c>) runs, or <see langword="null"/>.
    /// </summary>
    internal static IMethodSymbol? GetReachedMember(SyntaxNode node, SemanticModel semanticModel)
    {
        switch (node)
        {
            case UsingStatementSyntax usingStatement:
            {
                var resource = usingStatement.Declaration is { } declaration
                    ? semanticModel.GetTypeSymbol(declaration.Type)
                    : usingStatement.Expression is { } expression ? semanticModel.GetTypeSymbol(expression) : null;
                return FindDispose(resource, semanticModel.Compilation);
            }

            case LocalDeclarationStatementSyntax { UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword } local
                when local.AwaitKeyword.IsKind(SyntaxKind.None):
                return FindDispose(semanticModel.GetTypeSymbol(local.Declaration.Type), semanticModel.Compilation);

            case InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0 } invocation
                when IsDisposeName(invocation.Expression) &&
                     semanticModel.GetSymbol(invocation) is IMethodSymbol method &&
                     ManagedMemberKinds.Classify(method.OriginalDefinition) != ManagedMemberKind.None:
                return method.OriginalDefinition;

            default:
                return null;
        }
    }

    /// <summary>The <c>Dispose</c> that a <c>using</c> of <paramref name="resource"/> runs, when it is a struct member that gets a copy.</summary>
    internal static IMethodSymbol? FindDispose(ITypeSymbol? resource, Compilation compilation) =>
        resource is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsGenericType: false } type &&
        type.SpecialType == SpecialType.None &&
        UsingDisposeLookup.Find(type, compilation)?.OriginalDefinition is { } dispose &&
        ManagedMemberKinds.Classify(dispose) == ManagedMemberKind.Dispose
            ? dispose
            : null;

    /// <summary>
    /// What makes <paramref name="member"/> need a copy, as a noun phrase for GSH0140 (<c>an operator macro</c>, <c>a call
    /// of 'F', which needs the managed path's own rewrite</c>).
    /// </summary>
    public static string Describe(IMethodSymbol member, Compilation compilation)
    {
        if (!member.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return "a construct";
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        foreach (var node in declaration.DescendantNodes())
        {
            if (ManagedRewriteClassifier.IsRequiredRewrite(node, model) &&
                ManagedRewriteClassifier.Describe(node, model) is { } description)
            {
                return description;
            }
        }

        foreach (var callee in ManagedVersionAnalysis.GetReferencedDeviceFunctions(declaration, model))
        {
            if (ManagedVersionAnalysis.Needs(callee, compilation))
            {
                return $"a call of '{callee.Name}', which needs the managed path's own rewrite";
            }
        }

        foreach (var reached in GetReachedMembers(declaration, model))
        {
            if (NeedOf(reached, compilation) == ManagedCopyNeed.Required)
            {
                return $"a call of '{reached.ContainingType.Name}.{reached.Name}', which needs the managed path's own rewrite";
            }
        }

        return "a construct";
    }

    private static bool IsDisposeName(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: nameof(IDisposable.Dispose) };

    private static ManagedCopyNeed Compute(IMethodSymbol member, Compilation compilation)
    {
        if (!member.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree) ||
            !declaration.HasBody())
        {
            return ManagedCopyNeed.None;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var need = ManagedCopyNeed.None;
        foreach (var node in declaration.DescendantNodes())
        {
            if (ManagedRewriteClassifier.IsRequiredRewrite(node, model))
            {
                return ManagedCopyNeed.Required;
            }

            if (ManagedRewriteClassifier.IsSemanticRewrite(node, model))
            {
                need = ManagedCopyNeed.Improves;
            }
        }

        foreach (var callee in ManagedVersionAnalysis.GetReferencedDeviceFunctions(declaration, model))
        {
            if (ManagedVersionAnalysis.Needs(callee, compilation))
            {
                return ManagedCopyNeed.Required;
            }
        }

        foreach (var reached in GetReachedMembers(declaration, model))
        {
            var reachedNeed = NeedOf(reached, compilation);
            if (reachedNeed > need)
            {
                need = reachedNeed;
            }
        }

        return need;
    }
}
