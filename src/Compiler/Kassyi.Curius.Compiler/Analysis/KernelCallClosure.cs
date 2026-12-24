#pragma warning disable SA1402 // The member is the vocabulary of the closure beside it

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>A kernel or suspending device function with the declaration that holds its body.</summary>
internal readonly record struct GpuMember(
    IMethodSymbol Method,
    MethodDeclarationSyntax Declaration,
    SemanticModel Model);

/// <summary>
/// The launchable kernels of a compilation, the suspending device functions each one reaches in this compilation, and
/// the reverse: the kernels that reach a device function.
/// </summary>
internal static class KernelCallClosure
{
    private static readonly ConditionalWeakTable<Compilation, Graph> s_graphs = new();

    /// <summary>The launchable kernels with a body, keyed by their C++ name.</summary>
    public static IReadOnlyDictionary<string, GpuMember> GetKernels(Compilation compilation) =>
        s_graphs.GetValue(compilation, static c => new Graph(c)).Kernels;

    /// <summary>The launchable kernels that reach the device function <paramref name="function"/>.</summary>
    public static ImmutableArray<GpuMember> KernelsReaching(IMethodSymbol function, Compilation compilation) =>
        s_graphs.GetValue(compilation, static c => new Graph(c)).FindReaching(function);

    /// <summary>
    /// <paramref name="root"/>, then every suspending device function that it reaches, breadth first. A device function
    /// of another assembly has no body here and is not listed.
    /// </summary>
    public static ImmutableArray<GpuMember> Of(GpuMember root, Compilation compilation)
    {
        var members = ImmutableArray.CreateBuilder<GpuMember>();
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var visitedDefinitions = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var queue = new Queue<GpuMember>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var member = queue.Dequeue();
            members.Add(member);

            var (method, declaration, _) = member;
            if (declaration.GetBodyNode() is not { } body)
            {
                continue;
            }

            foreach (var site in DirectCallees.Of([body], TypeArgumentMap.Of(method), compilation))
            {
                if (CalleeSite.IsOperatorMacro(site, compilation) ||
                    site.Callee.MethodKind is not (MethodKind.Ordinary or MethodKind.ReducedExtension) ||
                    !site.Callee.HasDeviceFunctionAttribute() ||
                    !SuspensionAnalysis.IsSuspendingFunction(site.Callee, compilation))
                {
                    continue;
                }

                var canonical = SuspensionAnalysis.ToCanonicalDefinitionPart(
                    site.Callee.GetConstructedReducedFrom() ?? site.Callee);
                var definition = GenericExpansion.GetCanonicalDefinition(canonical);
                if (!visited.Add(canonical))
                {
                    continue;
                }

                // Prevent unbounded expansion on polymorphic recursion while still following distinct normalizations
                if (!visitedDefinitions.Add(definition) &&
                    GenericExpansion.GetExpandingCallees(GenericExpansion.GetCanonicalDefinition(method), compilation)
                        .AsStackEnumerable()
                        .Any(definition, static (expanding, own) => expanding.IsEqualTo(own)))
                {
                    continue;
                }

                if (SuspensionAnalysis.TryGetDeviceFunctionBody(definition, compilation, out var calleeDeclaration) &&
                    calleeDeclaration.HasBody())
                {
                    var calleeModel = compilation.GetCachedSemanticModel(calleeDeclaration.SyntaxTree);
                    queue.Enqueue(new GpuMember(canonical, calleeDeclaration, calleeModel));
                }
            }
        }

        return members.ToImmutable();
    }

    // One key for a device function whichever construction or partial part names it
    private static IMethodSymbol KeyOf(IMethodSymbol function) =>
        GenericExpansion.GetCanonicalDefinition(function.PartialDefinitionPart ?? function);

    private static Dictionary<string, GpuMember> CollectKernels(Compilation compilation)
    {
        var kernelsByName = new Dictionary<string, GpuMember>(StringComparer.Ordinal);
        var seen = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetCachedSemanticModel(tree);
            var declarations = tree.GetRoot()
                .DescendantNodes(static node =>
                    node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax);
            foreach (var node in declarations)
            {
                if (node is not MethodDeclarationSyntax declaration ||
                    model.GetDeclaredSymbol(declaration) is not { } declared)
                {
                    continue;
                }

                var symbol = declared.PartialDefinitionPart ?? declared;
                if (!seen.Add(symbol) ||
                    !symbol.HasAttribute(KnownAttributes.GpuKernel) ||
                    !KernelDeclaration.IsLaunchable(symbol, compilation, CancellationToken.None))
                {
                    continue;
                }

                var (bodyDeclaration, bodyModel) = GpuKernelGenerator.GetBodyDeclaration(declaration, symbol, model);
                if (!bodyDeclaration.HasBody())
                {
                    continue;
                }

                kernelsByName[GlobalCppNames.GetKernelName(symbol)] = new GpuMember(symbol, bodyDeclaration, bodyModel);
            }
        }

        return kernelsByName;
    }

    private sealed class Graph
    {
        private readonly Lazy<Dictionary<IMethodSymbol, ImmutableArray<GpuMember>>> _reaching;

        public Graph(Compilation compilation)
        {
            Kernels = CollectKernels(compilation);
            _reaching = new Lazy<Dictionary<IMethodSymbol, ImmutableArray<GpuMember>>>(() => Reverse(compilation));
        }

        public Dictionary<string, GpuMember> Kernels { get; }

        public ImmutableArray<GpuMember> FindReaching(IMethodSymbol function) =>
            _reaching.Value.TryGetValue(KeyOf(function), out var kernels) ? kernels : ImmutableArray<GpuMember>.Empty;

        private Dictionary<IMethodSymbol, ImmutableArray<GpuMember>> Reverse(Compilation compilation)
        {
            var reaching = new Dictionary<IMethodSymbol, ImmutableArray<GpuMember>>(SymbolEqualityComparer.Default);
            var keys = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            foreach (var kernel in Kernels.Values)
            {
                var members = Of(kernel, compilation);
                keys.Clear();
                for (var i = 1; i < members.Length; i++)
                {
                    var key = KeyOf(members[i].Method);
                    if (keys.Add(key))
                    {
                        reaching[key] = reaching.TryGetValue(key, out var kernels)
                            ? kernels.Add(kernel)
                            : ImmutableArray.Create(kernel);
                    }
                }
            }

            return reaching;
        }
    }
}
