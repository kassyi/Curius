using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The static shared memory of a kernel: the <c>SharedMemory&lt;T&gt;</c> declarations with a constant count in the
/// kernel and in the device functions it reaches, and the <c>__shared__</c> variables that the prelude adds.
/// </summary>
/// <remarks>
/// [WHY] A block has at most 48 KB of static shared memory on every GPU, whatever its opt-in for more dynamic shared
/// memory (<see cref="MaxStaticBytes"/>); the CUDA build of a kernel above it fails in ptxas with no Curius diagnostic (#695).
/// ptxas adds the <c>__shared__</c> variables of the entry function, of every function it calls and of the prelude
/// functions it uses. A <c>__shared__</c> variable of a function has one storage for all its calls, so a declaration counts
/// once however often its function is called or its statement is executed, and once per construction of a generic
/// function. The count is an estimate: a declaration whose element size is not known (a type parameter), a function
/// of another assembly without a record, and the padding that ptxas inserts between variables are not counted, while a
/// declaration that the CUDA compiler removes because the result does not need its memory is counted. It matches ptxas
/// when the CUDA compiler keeps every array, and the rule that reports it is a warning.
/// </remarks>
internal static class StaticSharedMemoryAnalysis
{
    /// <summary>The bytes of static shared memory a block can have on every GPU (0xC000).</summary>
    public const long MaxStaticBytes = 49152;

    // [WHY] ptxas adds the <c>__shared__</c> variables of the prelude functions a kernel uses to its own. The table is
    // checked against the text of the prelude by a test, so a new variable of the prelude cannot be forgotten.
    private static readonly PreludeSharedReservation[] s_preludeReservations =
    [
        // Counted for every kernel, but not certain: the CUDA compiler removes it from a module in which nothing reads it
        new(CuriusInternalNames.Prelude.LaunchEpoch, 4, PreludeSharedCondition.Always),
        new("leader", 4, PreludeSharedCondition.GridBarrier),
        // The block reduction of a fused StackLinq reduction in a cooperative kernel: 33 elements per instantiation, not
        // counted
        new("slots", 0, PreludeSharedCondition.NotCounted),
        new("total", 0, PreludeSharedCondition.NotCounted)
    ];

    private static readonly PerCompilationSymbolCache<IMethodSymbol, StaticSharedTotal> s_totals = new();

    /// <summary>The <c>__shared__</c> variables of the prelude, with what each costs a kernel.</summary>
    public static ImmutableArray<PreludeSharedReservation> PreludeReservations =>
        ImmutableArray.Create(s_preludeReservations);

    /// <summary>The static shared memory of <paramref name="kernel"/>.</summary>
    public static StaticSharedTotal GetKernelBytes(IMethodSymbol kernel, Compilation compilation) =>
        s_totals.For(compilation).GetOrAdd(kernel, k => ComputeKernelBytes(k, compilation));

    /// <summary>
    /// The sites of static shared memory that <paramref name="function"/> reaches, in its own body and through the
    /// functions it calls, as <c>"&lt;site key&gt;:&lt;bytes&gt;"</c> for its export record (the bytes are -1 for a
    /// declaration of an unknown size), without repeats.
    /// </summary>
    public static EquatableArray<string> GetRecordedSites(IMethodSymbol function, Compilation compilation)
    {
        var collector = new Collector(compilation);
        collector.AddFunction(function);
        if (function.TryGetDeclaringSyntax(out MethodDeclarationSyntax? declaration) &&
            compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            foreach (var reached in DeviceFunctionReach.GetReachedFunctions(function, declaration, compilation))
            {
                collector.AddFunction(reached);
            }
        }

        var sites = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in collector.Entries)
        {
            sites.Add(entry.Key.ToString("x16", CultureInfo.InvariantCulture) + ":" +
                      entry.Bytes.ToString(CultureInfo.InvariantCulture));
        }

        foreach (var recorded in collector.ImportedSites)
        {
            sites.Add(recorded);
        }

        return sites.ToImmutableArray().AsEquatableArray();
    }

    private static StaticSharedTotal ComputeKernelBytes(IMethodSymbol kernel, Compilation compilation)
    {
        // A kernel without a body in the compilation has nothing to count
        if (!kernel.TryGetDeclaringSyntax(out MethodDeclarationSyntax? declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return new StaticSharedTotal(0, 0, GetPreludeBytes(reachesGridBarrier: false), IsComplete: false);
        }

        var collector = new Collector(compilation);
        collector.AddBody((SyntaxNode?)declaration.Body ?? declaration.ExpressionBody, kernel);
        var own = collector.Total;
        var reachesGridBarrier = BodyHasGridBarrier(declaration, compilation);
        foreach (var reached in DeviceFunctionReach.GetReachedFunctions(kernel, declaration, compilation))
        {
            collector.AddFunction(reached);
        }

        return new StaticSharedTotal(
            own,
            collector.Total - own,
            GetPreludeBytes(reachesGridBarrier || collector.ReachesGridBarrier),
            !collector.HasUnknown);
    }

    private static long GetPreludeBytes(bool reachesGridBarrier)
    {
        var bytes = 0L;
        foreach (var reservation in s_preludeReservations)
        {
            if (reservation.Condition == PreludeSharedCondition.Always ||
                (reservation.Condition == PreludeSharedCondition.GridBarrier && reachesGridBarrier))
            {
                bytes += reservation.Bytes;
            }
        }

        return bytes;
    }

    // Gpu.SyncGrid() written in the body of the kernel (the functions it calls are asked as functions)
    private static bool BodyHasGridBarrier(MethodDeclarationSyntax declaration, Compilation compilation)
    {
        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        return declaration.DescendantNodes()
            .AsStackEnumerable()
            .OfType<InvocationExpressionSyntax>()
            .Any(model, static (invocation, m) =>
                m.GetSymbol(invocation) is IMethodSymbol callee &&
                SyncIntrinsicClassifier.Classify(callee).Kind == SyncIntrinsicKind.GridBarrier);
    }

    /// <summary>One static <c>SharedMemory&lt;T&gt;</c> declaration: its site key and its size (-1 when unknown).</summary>
    private readonly record struct SharedEntry(ulong Key, long Bytes);

    // Collects the static declarations of the functions it is given. A function is added once by its caller
    // (the walk visits each construction once), so a declaration counts once per construction.
    private sealed class Collector(Compilation compilation)
    {
        private readonly HashSet<string> _importedSeen = new(StringComparer.Ordinal);
        private readonly ITranspilerDialect _dialect = TranspilerDialects.Create("Cuda");

        public List<SharedEntry> Entries { get; } = [];

        public List<string> ImportedSites { get; } = [];

        /// <summary>Whether a declaration or a function was met whose size is not known.</summary>
        public bool HasUnknown { get; private set; }

        /// <summary>The bytes of every known declaration met so far, those recorded by other assemblies included.</summary>
        public long Total { get; private set; }

        /// <summary>Whether a function that was added reaches the grid barrier.</summary>
        public bool ReachesGridBarrier { get; private set; }

        public void AddFunction(IMethodSymbol function)
        {
            var definition = DeviceFunctionEffects.GetDefinition(function);

            // A local function is a part of the body it is written in, which is scanned whole
            if (definition.MethodKind == MethodKind.LocalFunction)
            {
                return;
            }

            if (DeviceFunctionBodies.TryGet(definition, compilation, out var bodies))
            {
                foreach (var body in bodies)
                {
                    AddBody(body, function);
                }

                ReachesGridBarrier |= SuspensionAnalysis.ReachesGridBarrier(function, compilation);
                return;
            }

            if (DeviceExportTable.TryFindFunction(function, compilation, out var imported))
            {
                AddImported(imported.Record.Traits.StaticSharedMemorySites);
                ReachesGridBarrier |= imported.IsCompatible && imported.Record.Traits.ReachesGridBarrier;
            }
        }

        private void AddImported(EquatableArray<string> recorded)
        {
            if (recorded.IsDefaultOrEmpty)
            {
                return;
            }

            foreach (var site in recorded)
            {
                // The function of another assembly lists every site it reaches, so two of its functions that share a
                // callee name the same site: it counts once
                if (!_importedSeen.Add(site))
                {
                    continue;
                }

                ImportedSites.Add(site);
                var colon = site.LastIndexOf(':');
                if (colon > 0 &&
                    long.TryParse(site.AsSpan(colon + 1).ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out var bytes) &&
                    bytes >= 0)
                {
                    Total += bytes;
                }
                else
                {
                    HasUnknown = true;
                }
            }
        }

        public void AddBody(SyntaxNode? body, IMethodSymbol function)
        {
            if (body is null || !compilation.ContainsSyntaxTree(body.SyntaxTree))
            {
                return;
            }

            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            var arguments = TypeArgumentMap.Of(function);
            foreach (var node in body.DescendantNodesAndSelf())
            {
                if (node is not BaseObjectCreationExpressionSyntax creation ||
                    model.GetTypeSymbol(creation) is not INamedTypeSymbol { TypeArguments.Length: 1 } type ||
                    !type.IsSharedMemoryType() ||
                    !InitializationSyntaxExtractor.TryGetObjectCreationFirstArgument(creation, out var count) ||
                    count is null ||
                    model.GetSafeConstantValue(count) is not { HasValue: true } constant)
                {
                    continue;
                }

                // A negative count is CURI0117, and a count of 0 declares nothing
                var elements = Convert.ToInt64(constant.Value ?? 0, CultureInfo.InvariantCulture);
                if (elements <= 0)
                {
                    continue;
                }

                // A creation in a field or property initializer has no site key: the total is incomplete instead of
                // the analyzer throwing
                if (!SharedMemorySiteKey.HasBodyOwner(creation))
                {
                    HasUnknown = true;
                    continue;
                }

                var key = SharedMemorySiteKey.Compute(model, creation);
                var element = arguments.Substitute(type.TypeArguments[0]);
                if (ContainsTypeParameter(element))
                {
                    HasUnknown = true;
                    Entries.Add(new SharedEntry(key, -1));
                    continue;
                }

                var bytes = elements * TypeLayoutCalculator.GetDeviceLayout(element, _dialect).Size;
                Entries.Add(new SharedEntry(key, bytes));
                Total += bytes;
            }
        }

        private static bool ContainsTypeParameter(ITypeSymbol type) => type switch
        {
            ITypeParameterSymbol => true,
            IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
            IPointerTypeSymbol pointer => ContainsTypeParameter(pointer.PointedAtType),
            INamedTypeSymbol named => named.TypeArguments
                .AsStackEnumerable()
                .Any(static argument => ContainsTypeParameter(argument)),
            _ => false
        };
    }
}

/// <summary>The static shared memory of a kernel, in bytes.</summary>
/// <param name="Own">The declarations in the body of the kernel.</param>
/// <param name="Callees">The declarations in the device functions it reaches.</param>
/// <param name="Internal">The <c>__shared__</c> variables of the prelude that the kernel uses.</param>
/// <param name="IsComplete">
/// Whether every declaration and function that was met has a known size; when it has not, the total leaves those out.
/// </param>
internal readonly record struct StaticSharedTotal(long Own, long Callees, long Internal, bool IsComplete)
{
    /// <summary>The total of the three parts.</summary>
    public long Total => Own + Callees + Internal;
}

/// <summary>A <c>__shared__</c> variable of the prelude and when a kernel pays for it.</summary>
/// <param name="Name">The name of the variable in <c>Prelude.cu</c>.</param>
/// <param name="Bytes">Its size in bytes.</param>
/// <param name="Condition">For which kernels it is counted.</param>
internal readonly record struct PreludeSharedReservation(string Name, long Bytes, PreludeSharedCondition Condition);

/// <summary>For which kernels a <c>__shared__</c> variable of the prelude is counted.</summary>
internal enum PreludeSharedCondition
{
    /// <summary>Every kernel.</summary>
    Always,

    /// <summary>A kernel that reaches the grid barrier.</summary>
    GridBarrier,

    /// <summary>Only a form that the analysis does not follow uses it: it is not counted.</summary>
    NotCounted
}
