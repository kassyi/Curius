using Kassyi.Curius.Compiler.Instantiation;
namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the <c>[GpuDeviceFunction]</c> methods that need a managed version (#711): a copy of the body, rewritten for the
/// managed path, which the managed bodies Curius emits call instead of the user's method.
/// </summary>
/// <remarks>
/// <para>
/// The managed path runs a device function that does not suspend as the user's own C# method, which no generated code
/// is part of. A body with a managed-only semantic rewrite (<see cref="ManagedRewriteClassifier"/>: an operator macro,
/// whose operator throws <c>GpuOnlyException</c>, or a <c>float</c>/<c>double</c> <c>StackLinq</c> <c>Sum</c> call that
/// must sum sequentially) would run wrongly there, and so would a body that calls such a
/// function. Those functions get a managed version; every other one keeps running as the user wrote it. A function
/// that suspends has a state machine, whose body the rewriter already rewrites, so it never needs one.
/// </para>
/// <para>
/// A device function of another assembly has no body in the compilation; its assembly recorded whether it emitted a
/// managed version (<see cref="Models.DeviceExportRecord.FunctionTraits.ManagedVersion"/>).
/// </para>
/// </remarks>
internal static class ManagedVersionAnalysis
{
    // [WHY] Only the queried function is cached, as in SuspensionAnalysis: a depth-first walk that stops at an already
    // visited function would record a wrong 'false' for the functions inside a cycle.
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_needs = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_direct = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_needsRace = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_directRace = new();

    /// <summary>
    /// Whether <paramref name="method"/> is a device function that needs a managed version: one that does not suspend
    /// and whose body holds a managed-only semantic rewrite, or calls (or names as a method group) a device function
    /// that needs one. For a function of another assembly, whether its assembly emitted one.
    /// </summary>
    public static bool Needs(IMethodSymbol method, Compilation compilation)
    {
        var definition = GetDefinition(method);
        if (!SuspensionAnalysis.TryGetDeviceFunctionBody(definition, compilation, out _))
        {
            return IsImportedWithManagedVersion(definition, compilation);
        }

        var cache = s_needs.For(compilation);
        return cache.GetOrAdd(definition,
            m => Reaches(m, compilation, cache, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default)));
    }

    /// <summary>
    /// Whether the managed bodies Curius emits call the managed version of <paramref name="method"/> instead of the user's
    /// method: a device function of this compilation that needs one, whose containing types are all <c>partial</c>
    /// (the version is written into them) and whose body names no file-local type (CURI0119,
    /// <see cref="Transpiler.FileLocalNames"/>), or one of another assembly that recorded one.
    /// </summary>
    /// <remarks>
    /// CURI0036 requires <c>partial</c> on the class or struct of every device function; the check covers the types that contain
    /// it, for which nothing is emitted and nothing is routed.
    /// </remarks>
    public static bool HasManagedVersion(IMethodSymbol method, Compilation compilation)
    {
        var definition = GetDefinition(method);
        if (!definition.HasAttribute(KnownAttributes.GpuDeviceFunction))
        {
            return false;
        }

        if (!SuspensionAnalysis.TryGetDeviceFunctionBody(definition, compilation, out _))
        {
            return IsImportedWithManagedVersion(definition, compilation);
        }

        // An async device function has no copy (CURI0046)
        if (!ManagedStateMachineAvailability.AreContainingTypesPartial(definition) ||
            AsyncDefinitions.IsLeftOut(definition, compilation))
        {
            return false;
        }

        // A function that the managed path must rewrite has a version unless its copy cannot be written. One that only
        // reports its accesses to the race entries (NeedsRaceReports) runs correctly as the user wrote it, so it has a
        // version only where a copy can be written without a trace of the file-local types (CURI0119); it never makes a
        // kernel unavailable
        return Needs(definition, compilation)
            ? !FileLocalNames.BlocksCopy(definition, compilation)
            : NeedsRaceReports(definition, compilation) &&
              FileLocalNames.FindOwnName(definition, compilation) is null &&
              !FileLocalNames.BlocksCopy(definition, compilation);
    }

    /// <summary>
    /// Whether <paramref name="method"/> gets an initialization copy: a function without a managed version
    /// (<see cref="HasManagedVersion"/>) that a GPU thread of its own type must not call as the user wrote it
    /// (<see cref="NeedsInitializationCopy"/>). Only the managed bodies of the declaring type call the copy.
    /// </summary>
    /// <remarks>
    /// [WHY] The user's method computes the same, so code of another type keeps calling it, which starts the
    /// initialization as the C# call does, and no other assembly is told about the copy. Nothing is made where a copy
    /// cannot be written: a generic function (CURI0123), an async one (CURI0046), one with a file-local type (CURI0119).
    /// </remarks>
    public static bool HasInitializationCopy(IMethodSymbol method, Compilation compilation)
    {
        var definition = GetDefinition(method);
        return definition.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
               NeedsInitializationCopy(definition, compilation) &&
               !HasManagedVersion(definition, compilation) &&
               ManagedStateMachineAvailability.AreContainingTypesPartial(definition) &&
               !AsyncDefinitions.IsLeftOut(definition, compilation) &&
               !GenericDefinitions.IsLeftOut(definition, compilation) &&
               FileLocalNames.FindOwnName(definition, compilation) is null &&
               !FileLocalNames.BlocksCopy(definition, compilation);
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a device function of this compilation that does not suspend and that a GPU
    /// thread of its own type must not call as the user wrote it: a static method of a type with a static constructor,
    /// whose copy goes into a holder (<see cref="IsCopyHeld"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] Calling a static method of a type with a static constructor starts the initialization of the type
    /// (ECMA-335 II.10.5.3.1), and a thread that starts it while another thread runs it waits for that thread. A GPU
    /// thread of the managed stack model runs on a worker thread, and a launch from the static constructor waits for
    /// the GPU threads, so the code of the type calls the copy, which a nested class without a static constructor
    /// holds (<c>ManagedHolder</c>, #2849). A type with static field initializers and no static
    /// constructor is initialized at its first static field access, which device code does not make (CURI0065), so
    /// calling its methods starts nothing. Like <see cref="NeedsRaceReports"/>, this is not a question of what the
    /// function computes.
    /// </remarks>
    public static bool NeedsInitializationCopy(IMethodSymbol method, Compilation compilation)
    {
        var definition = GetDefinition(method);
        return SuspensionAnalysis.TryGetDeviceFunctionBody(definition, compilation, out _) &&
               StartsTypeInitialization(definition) && IsCopyHeld(definition) &&
               !SuspensionAnalysis.IsSuspendingFunction(definition, compilation);
    }

    /// <summary>
    /// Whether the copies of <paramref name="method"/>, a method of this compilation, go into a nested class without a
    /// static constructor (<c>ManagedHolder</c>): those of a static method of a type that runs code to initialize
    /// itself (a static constructor or an initializer of a static member). Not for a type that is, or is nested in, an
    /// interface with an <c>in</c> or <c>out</c> type parameter, which cannot declare a class (CS8427).
    /// </summary>
    public static bool IsCopyHeld(IMethodSymbol method)
    {
        // Roslyn gives a type of source a static constructor for its initializers as well, an implicitly declared one
        if (!method.IsStatic || method.ContainingType.StaticConstructors.IsEmpty)
        {
            return false;
        }

        for (var type = method.ContainingType; type is not null; type = type.ContainingType)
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
    /// Whether calling the static method <paramref name="method"/> starts the initialization of its type
    /// (<see cref="HasStaticConstructor"/>).
    /// </summary>
    public static bool StartsTypeInitialization(IMethodSymbol method) =>
        method.IsStatic && method.ContainingType is { } type && HasStaticConstructor(type);

    /// <summary>
    /// Whether <paramref name="type"/> declares a static constructor, so that the runtime initializes it before the
    /// first call of one of its static methods (it is not <c>beforefieldinit</c>).
    /// </summary>
    public static bool HasStaticConstructor(INamedTypeSymbol type) =>
        type.StaticConstructors
            .AsStackEnumerable()
            .Any(static constructor => !constructor.IsImplicitlyDeclared);

    /// <summary>
    /// Whether <paramref name="method"/> is a device function that does not suspend and whose copy would report an
    /// access to memory that other GPU threads can see to the race entries: its own body holds one
    /// (<see cref="HasDirectRaceAccess"/>), or it calls (or names as a method group) a device function that has a managed
    /// version or would. For a function of another assembly, whether its assembly emitted a managed version.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="Needs"/>, this is not a question of what the function computes: the user's method gives the same
    /// values, and only the reports are missing from it.
    /// </remarks>
    public static bool NeedsRaceReports(IMethodSymbol method, Compilation compilation)
    {
        var definition = GetDefinition(method);
        if (!SuspensionAnalysis.TryGetDeviceFunctionBody(definition, compilation, out _))
        {
            return IsImportedWithManagedVersion(definition, compilation);
        }

        var cache = s_needsRace.For(compilation);
        return cache.GetOrAdd(definition,
            m => ReachesRaceAccess(m, compilation, cache, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default)));
    }

    /// <summary>
    /// Whether the body of <paramref name="declaration"/> holds an access that the managed path reports to the race
    /// entries itself (<see cref="ManagedRaceAccess.IsReported"/>), not counting the functions it calls.
    /// </summary>
    public static bool HasDirectRaceAccess(IMethodSymbol method, MethodDeclarationSyntax declaration,
        Compilation compilation)
    {
        var cache = s_directRace.For(compilation);
        var definition = GetDefinition(method);
        if (cache.TryGetValue(definition, out var known))
        {
            return known;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var found = declaration.DescendantNodes()
            .AsStackEnumerable()
            .Any(model, static (node, m) => ManagedRaceAccess.IsReported(node, m));
        return cache.GetOrAdd(definition, found);
    }

    /// <summary>
    /// Whether the body of <paramref name="declaration"/> holds a managed-only semantic rewrite itself
    /// (<see cref="ManagedRewriteClassifier.IsSemanticRewrite"/>), not counting the functions it calls.
    /// </summary>
    public static bool HasDirectRewrite(IMethodSymbol method, MethodDeclarationSyntax declaration, Compilation compilation)
    {
        var cache = s_direct.For(compilation);
        var definition = GetDefinition(method);
        if (cache.TryGetValue(definition, out var known))
        {
            return known;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var found = declaration.DescendantNodes()
            .AsStackEnumerable()
            .Any(model, static (node, m) => ManagedRewriteClassifier.IsSemanticRewrite(node, m));
        return cache.GetOrAdd(definition, found);
    }

    /// <summary>
    /// The definitions of the <c>[GpuDeviceFunction]</c> methods that <paramref name="body"/> calls or names as a method
    /// group, with repeats: a reduced extension call as the extension method, a generic call as the generic definition.
    /// </summary>
    internal static IEnumerable<IMethodSymbol> GetReferencedDeviceFunctions(SyntaxNode body, SemanticModel semanticModel)
    {
        foreach (var node in body.DescendantNodes())
        {
            // The name of each call and method group: F, T.F, x.F, F<int>
            if (node is SimpleNameSyntax &&
                semanticModel.GetSymbolInfo(node).Symbol is IMethodSymbol method &&
                GetDefinition(method) is var definition &&
                definition.HasAttribute(KnownAttributes.GpuDeviceFunction))
            {
                yield return definition;
            }
        }
    }

    /// <summary>The method that <paramref name="method"/> refers to: the extension method of a reduced call, as declared.</summary>
    internal static IMethodSymbol GetDefinition(IMethodSymbol method) => (method.ReducedFrom ?? method).OriginalDefinition;

    private static bool Reaches(IMethodSymbol method, Compilation compilation,
        ConcurrentDictionary<IMethodSymbol, bool> cache, HashSet<IMethodSymbol> visited)
    {
        if (!visited.Add(method))
        {
            return false;
        }

        if (!SuspensionAnalysis.TryGetDeviceFunctionBody(method, compilation, out var declaration))
        {
            return IsImportedWithManagedVersion(method, compilation);
        }

        // A state machine is rewritten as a whole; a function that suspends calls no function that does not
        if (SuspensionAnalysis.IsSuspendingFunction(method, compilation))
        {
            return false;
        }

        // A function that was queried itself has its full answer
        if (cache.TryGetValue(method, out var known))
        {
            return known;
        }

        if (HasDirectRewrite(method, declaration, compilation))
        {
            return true;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        foreach (var callee in GetReferencedDeviceFunctions(declaration, model))
        {
            if (Reaches(callee, compilation, cache, visited))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ReachesRaceAccess(IMethodSymbol method, Compilation compilation,
        ConcurrentDictionary<IMethodSymbol, bool> cache, HashSet<IMethodSymbol> visited)
    {
        if (!visited.Add(method))
        {
            return false;
        }

        if (!SuspensionAnalysis.TryGetDeviceFunctionBody(method, compilation, out var declaration))
        {
            return IsImportedWithManagedVersion(method, compilation);
        }

        // A state machine is rewritten as a whole
        if (SuspensionAnalysis.IsSuspendingFunction(method, compilation))
        {
            return false;
        }

        if (cache.TryGetValue(method, out var known))
        {
            return known;
        }

        // A function whose body runs a member with a managed copy (Transpiler.ManagedMemberCopies: the Dispose of a using,
        // the comparison of a Sort, a property) runs the copy only from a copy of its own. The user's function stays what
        // runs where no copy can be written, as on every other path of this method
        if (Transpiler.ManagedMemberCopies.RunsWrong(method, compilation))
        {
            return true;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        // A function that can call itself checks the stack in its copy (__curius_ensure_stack): like a report to the race
        // entries, that changes how the function fails and not what it computes
        if (HasDirectRaceAccess(method, declaration, compilation) ||
            HasDirectRewrite(method, declaration, compilation) ||
            RecursionCycles.IsRecursive(method, compilation) ||
            RecursionCycles.HasRecursiveLocalFunction(declaration, model))
        {
            return true;
        }

        foreach (var callee in GetReferencedDeviceFunctions(declaration, model))
        {
            if (ReachesRaceAccess(callee, compilation, cache, visited))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsImportedWithManagedVersion(IMethodSymbol method, Compilation compilation) =>
        DeviceExportTable.TryFindFunction(method, compilation, out var imported) &&
        imported.Record.Traits.ManagedVersion;
}
