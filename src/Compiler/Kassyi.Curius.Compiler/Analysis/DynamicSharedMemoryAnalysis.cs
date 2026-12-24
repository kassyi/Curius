namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the dynamic <c>SharedMemory&lt;T&gt;</c> declarations (a count that is not a C# constant) that a kernel or a
/// <c>[GpuDeviceFunction]</c> reaches, directly or through other device functions.
/// </summary>
/// <remarks>
/// [WHY] On CUDA every dynamic declaration is one region per block, carved out of the one dynamic shared memory buffer
/// in the order a thread first reaches it (#439). A kernel owns the table of those regions; a device function that
/// reaches a declaration receives the table as a hidden argument. The CPU dialects and the managed output look a region
/// up by its site key instead, so they do not use this analysis.
/// </remarks>
internal static class DynamicSharedMemoryAnalysis
{
    /// <summary>The argument of <c>CURI0003</c> when a dynamic declaration is reached from code that has no table.</summary>
    public const string ReachedWithoutTable =
        "dynamic SharedMemory<T> reached outside a kernel or a static device function";

    /// <summary>
    /// The argument of <c>CURI0003</c> when a device function that reaches a dynamic declaration is named without being
    /// called (a method group), in a kernel as well: the delegate call cannot pass the table to the function.
    /// </summary>
    public const string PassedAsDelegate =
        "device function passed as a delegate (it reaches dynamic SharedMemory<T>, and a delegate call cannot pass " +
        "it the table of dynamic shared memory regions)";

    // [WHY] Only the queried function is cached: a depth-first walk that stops at an already visited function would
    // record a wrong 'false' for the functions inside a cycle (as in SuspensionAnalysis).
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_reaches = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<ulong>> s_sites = new();

    /// <summary>
    /// Reads the count of a <c>SharedMemory&lt;T&gt;</c> local declarator: the creation, its first argument and the
    /// argument's constant value, which is <see langword="null"/> for a dynamic declaration.
    /// </summary>
    /// <returns><see langword="false"/> when the declarator does not create a <c>SharedMemory&lt;T&gt;</c> with a count.</returns>
    public static bool TryGetCount(VariableDeclaratorSyntax declarator, SemanticModel semanticModel,
        [NotNullWhen(true)] out BaseObjectCreationExpressionSyntax? creation,
        [NotNullWhen(true)] out ExpressionSyntax? count, out int? constantCount)
    {
        constantCount = null;
        count = null;
        creation = GetCreation(declarator);
        return creation != null && TryGetCount(creation, semanticModel, out count, out constantCount);
    }

    /// <summary>
    /// The creation that initializes a <c>SharedMemory&lt;T&gt;</c> local declarator, also when it is written in
    /// parentheses; <see langword="null"/> for any other initializer (a copy of another local, the result of a call)
    /// and for no initializer.
    /// </summary>
    public static BaseObjectCreationExpressionSyntax? GetCreation(VariableDeclaratorSyntax declarator) =>
        declarator.Initializer is { } initializer
            ? initializer.Value.UnwrapParentheses() as BaseObjectCreationExpressionSyntax
            : null;

    /// <summary>
    /// Reads the count of a <c>SharedMemory&lt;T&gt;</c> creation (also one in a lowered tree, such as the assignment
    /// that a state machine's context gets): its first argument and the argument's constant value, which is
    /// <see langword="null"/> for a dynamic declaration.
    /// </summary>
    /// <returns><see langword="false"/> when the creation has no count.</returns>
    public static bool TryGetCount(BaseObjectCreationExpressionSyntax creation, SemanticModel semanticModel,
        [NotNullWhen(true)] out ExpressionSyntax? count, out int? constantCount)
    {
        constantCount = null;
        if (!InitializationSyntaxExtractor.TryGetObjectCreationFirstArgument(creation, out count) || count == null)
        {
            count = null;
            return false;
        }

        var constantValue = semanticModel.GetSafeConstantValue(count);
        constantCount = constantValue.HasValue ? Convert.ToInt32(constantValue.Value ?? 0) : null;
        return true;
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a device function that reaches a dynamic <c>SharedMemory&lt;T&gt;</c>
    /// declaration, in its own body or through the device functions it calls.
    /// </summary>
    public static bool ReachesDynamicSharedMemory(IMethodSymbol method, Compilation compilation)
    {
        var definition = method.OriginalDefinition;
        if (!SuspensionAnalysis.TryGetDeviceFunctionBody(definition, compilation, out _))
        {
            // A device function of another assembly: what its assembly recorded
            return DeviceExportTable.TryFindFunction(definition, compilation, out var imported) &&
                   imported.Record.Traits.ReachesDynamicSharedMemory;
        }

        return s_reaches.For(compilation).GetOrAdd(definition,
            m => Reaches(m, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default)));
    }

    /// <summary>
    /// The site keys (<see cref="SharedMemorySiteKey"/>) of the dynamic declarations that <paramref name="kernel"/>
    /// reaches, in ascending order without duplicates. The position of a key is the slot of its region in the table of the
    /// kernel.
    /// </summary>
    public static ImmutableArray<ulong> GetReachableSites(IMethodSymbol kernel, Compilation compilation)
    {
        var definition = kernel.OriginalDefinition;
        return s_sites.For(compilation).GetOrAdd(definition, m => CollectReachableSites(m, compilation));
    }

    private static ImmutableArray<ulong> CollectReachableSites(IMethodSymbol kernel, Compilation compilation)
    {
        if (!kernel.TryGetDeclaringSyntax(out MethodDeclarationSyntax? declaration) || !declaration.HasBody() ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return ImmutableArray<ulong>.Empty;
        }

        var sites = new SortedSet<ulong>();
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        CollectSites(declaration, compilation, sites, visited);
        return sites.ToImmutableArray();
    }

    private static void CollectSites(MethodDeclarationSyntax declaration, Compilation compilation, SortedSet<ulong> sites,
        HashSet<IMethodSymbol> visited)
    {
        var semanticModel = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        declaration.DescendantNodes()
            .AsStackEnumerable()
            .OfType<BaseObjectCreationExpressionSyntax>()
            .Where(semanticModel, static (creation, model) =>
                IsDynamicCreation(creation, model) && SharedMemorySiteKey.IsInMemberBody(model, creation))
            .Select(semanticModel, static (creation, model) => SharedMemorySiteKey.Compute(model, creation))
            .AddTo(sites);

        foreach (var callee in SuspensionAnalysis.GetDeviceFunctionCallees(declaration, compilation))
        {
            if (!visited.Add(callee))
            {
                continue;
            }

            if (SuspensionAnalysis.TryGetDeviceFunctionBody(callee, compilation, out var calleeDeclaration))
            {
                CollectSites(calleeDeclaration, compilation, sites, visited);
            }
            else if (DeviceExportTable.TryFindFunction(callee, compilation, out var imported))
            {
                // The sites that the function of another assembly reaches, as its assembly recorded them
                AddRecordedSites(imported.Record.Traits.DynamicSharedMemorySites, sites);
            }
        }
    }

    private static void AddRecordedSites(EquatableArray<string> recorded, SortedSet<ulong> sites)
    {
        foreach (var site in recorded)
        {
            if (ulong.TryParse(site, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var key))
            {
                sites.Add(key);
            }
        }
    }

    private static bool Reaches(IMethodSymbol method, Compilation compilation, HashSet<IMethodSymbol> visited)
    {
        if (!visited.Add(method))
        {
            return false;
        }

        if (!SuspensionAnalysis.TryGetDeviceFunctionBody(method, compilation, out var declaration))
        {
            return DeviceExportTable.TryFindFunction(method, compilation, out var imported) &&
                   imported.Record.Traits.ReachesDynamicSharedMemory;
        }

        var semanticModel = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var declaresDynamic = declaration.DescendantNodes()
            .AsStackEnumerable()
            .OfType<BaseObjectCreationExpressionSyntax>()
            .Any(semanticModel, static (creation, model) => IsDynamicCreation(creation, model));
        if (declaresDynamic)
        {
            return true;
        }

        foreach (var callee in SuspensionAnalysis.GetDeviceFunctionCallees(declaration, compilation))
        {
            if (Reaches(callee, compilation, visited))
            {
                return true;
            }
        }

        return false;
    }

    // A SharedMemory<T> creation with a count that is not a constant, which CUDA places in the dynamic buffer wherever
    // it is written (a declaration, a return, an argument)
    private static bool IsDynamicCreation(BaseObjectCreationExpressionSyntax creation, SemanticModel semanticModel) =>
        semanticModel.GetTypeSymbol(creation).IsSharedMemoryType() &&
        TryGetCount(creation, semanticModel, out _, out var constantCount) && constantCount == null;
}
