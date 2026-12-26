namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the device functions, struct members and local functions that can call themselves: the ones whose first
/// statement checks the stack (<c>__curius_ensure_stack</c>), so that a recursion that runs out of stack fails with
/// <see cref="InsufficientExecutionStackException"/> where C# fails with <c>StackOverflowException</c>.
/// </summary>
/// <remarks>
/// <para>
/// The vertices are the methods as constructed (<c>Walker.Run&lt;S&gt;</c>, not <c>Walker.Run&lt;T&gt;</c>), as
/// <see cref="TypeArgumentMap"/> reads their bodies: the call <c>step.Next(n)</c> of <c>T : IStep</c> has no body of its
/// own and ends the walk of the definition, while that of <c>S</c> reaches <c>S.Next</c>, which calls back. The edges
/// are the ones of <see cref="DirectCallees"/>, as <see cref="SuspensionAnalysis.ReachesRecursion"/> walks them, except
/// that a function of another assembly has none: it cannot call back into this assembly. A cycle of type arguments
/// that makes a new construction at every turn (<see cref="CallPathStep.StopsPolymorphicRecursion"/>) is a cycle of the
/// definitions on it.
/// </para>
/// <para>
/// A function that makes an indirect call (<c>delegate*</c>) is taken as recursive: the call can reach any function whose
/// address is taken, and every cycle through such a call passes it.
/// </para>
/// </remarks>
internal static class RecursionCycles
{
    // [WHY] The strongly connected components of the call graph are found once per compilation, not once per function:
    // a search from each function costs the square of the number of functions on a ring or a chain
    private static readonly ConditionalWeakTable<Compilation, RecursionGraph> s_graphs = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<IMethodSymbol>> s_callees = new();

    // The first ShownFunctions functions found are written as they come; the rest are only counted
    private const int ShownFunctions = 4;

    /// <summary>
    /// Whether <paramref name="method"/> (a device function, a member of a struct that is emitted, a constructor, an
    /// accessor or an operator) can reach itself through the calls of its body, directly or through other methods.
    /// </summary>
    public static bool IsRecursive(IMethodSymbol method, Compilation compilation)
    {
        var start = SuspensionAnalysis.ToCanonicalDefinitionPart(method.GetConstructedReducedFrom() ?? method);
        return GetGraph(compilation).IsRecursive(start);
    }

    /// <summary>
    /// The stack that the check of <paramref name="method"/>, which can call itself, asks for beyond its margin.
    /// </summary>
    public static RecursionStackReserve GetReserve(IMethodSymbol method, Compilation compilation)
    {
        var (frame, below, _) = GetStackUse(method, compilation);
        return RecursionStackReserve.Create(below + frame.AfterCheck);
    }

    /// <summary>
    /// The stack that the check of the local function <paramref name="function"/>, which can call itself, asks for
    /// beyond its margin. Its frame and calls are part of those of the member that declares it.
    /// </summary>
    public static RecursionStackReserve GetLocalFunctionReserve(IMethodSymbol function, Compilation compilation)
    {
        ISymbol? member = function;
        while (member is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
        {
            member = member.ContainingSymbol;
        }

        if (member is not IMethodSymbol method)
        {
            return default;
        }

        var (frame, below, _) = GetStackUse(method, compilation);
        // The other local functions of the member have no node of their own, so their frames and calls add up
        return RecursionStackReserve.Create(frame.Bytes + below);
    }

    /// <summary>
    /// The bytes of stack that a call of <paramref name="method"/> uses before a stack check runs, for the record of a
    /// function that another assembly calls.
    /// </summary>
    public static int GetEntryStackBytes(IMethodSymbol method, Compilation compilation) =>
        (int)Math.Min(GetStackUse(method, compilation).Entry.Native, int.MaxValue);

    /// <summary>
    /// Whether <paramref name="body"/> declares a local function that calls itself, directly or through other local
    /// functions (<see cref="SuspensionAnalysis.IsRecursiveLocalFunction"/>).
    /// </summary>
    public static bool HasRecursiveLocalFunction(SyntaxNode body, SemanticModel model) =>
        RemovedCalls.DescendantNodesThatRun(body, model)
            .AsStackEnumerable()
            .OfType<LocalFunctionStatementSyntax>()
            .Any(model, static (function, state) => SuspensionAnalysis.IsRecursiveLocalFunction(function, state));

    /// <summary>
    /// The functions that <paramref name="kernel"/> reaches and that can call themselves, as
    /// <c>Name at File.cu.cs(line,column); ...</c> (the first four, then <c>and N more</c>), or null when it reaches none.
    /// A device function of another assembly has no body here and is not looked into.
    /// </summary>
    public static string? Describe(IMethodSymbol kernel, Compilation compilation)
    {
        var start = SuspensionAnalysis.ToCanonicalDefinitionPart(kernel.GetConstructedReducedFrom() ?? kernel);
        var found = 0;
        using var writer = new SourceWriter();
        foreach (var (method, recursive) in GetGraph(compilation).Reach(start))
        {
            if (recursive && !method.IsEqualTo(start))
            {
                AppendFound(writer, method, ref found);
            }

            AppendRecursiveLocalFunctions(method, compilation, writer, ref found);
        }

        if (found == 0)
        {
            return null;
        }

        writer.AppendIf(found > ShownFunctions, $"; and {found - ShownFunctions} more");
        return writer.ToString();
    }

    private static void AppendFound(SourceWriter writer, IMethodSymbol function, ref int found)
    {
        if (found < ShownFunctions)
        {
            writer.AppendIf(found > 0, "; ");
            var name = function.MethodKind == MethodKind.Constructor ? function.ContainingType.Name : function.Name;
            var place = function.Locations.IsDefaultOrEmpty ? Location.None : function.Locations[0];
            writer.Append($"{name} at {SourcePlace.Format(place)}");
        }

        found++;
    }

    // The local functions of the body of method that call themselves
    private static void AppendRecursiveLocalFunctions(IMethodSymbol method, Compilation compilation,
        SourceWriter writer, ref int found)
    {
        if (!SuspensionAnalysis.TryGetReachableBodies(method, alsoKernels: true, compilation, out var bodies))
        {
            return;
        }

        foreach (var body in bodies)
        {
            if (!compilation.ContainsSyntaxTree(body.SyntaxTree))
            {
                continue;
            }

            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in RemovedCalls.DescendantNodesThatRun(body, model))
            {
                if (node is LocalFunctionStatementSyntax function &&
                    SuspensionAnalysis.IsRecursiveLocalFunction(function, model) &&
                    model.GetDeclaredSymbol<IMethodSymbol>(function) is { } symbol)
                {
                    AppendFound(writer, symbol, ref found);
                }
            }
        }
    }

    private static RecursionGraph GetGraph(Compilation compilation) =>
        s_graphs.GetValue(compilation,
            static c => new RecursionGraph(c, m => GetCallees(m, c), m => GetFrameSize(m, c)));

    private static (StackFrameSize Frame, StackBytes Below, StackBytes Entry) GetStackUse(IMethodSymbol method,
        Compilation compilation) =>
        GetGraph(compilation).GetStackUse(
            SuspensionAnalysis.ToCanonicalDefinitionPart(method.GetConstructedReducedFrom() ?? method));

    // The frame of a function of another assembly stands for all that it uses, as its assembly recorded it
    private static StackFrameSize GetFrameSize(IMethodSymbol method, Compilation compilation) =>
        SuspensionAnalysis.TryGetReachableBodies(method, alsoKernels: true, compilation, out var bodies)
            ? StackFrameSize.Of(bodies, TypeArgumentMap.Of(method), compilation)
            : DeviceExportTable.TryFind(method, out var imported) ||
              DirectCallees.TryFindImportedStruct(method, out imported)
                ? new StackFrameSize(
                    new StackBytes(imported.Record.Traits.StackBytes, imported.Record.Traits.StackBytes), default, 0)
                : default;

    private static ImmutableArray<IMethodSymbol> GetCallees(IMethodSymbol method, Compilation compilation)
    {
        var answers = s_callees.For(compilation);
        if (!answers.TryGetValue(method, out var callees))
        {
            callees = FindCallees(method, compilation);
            answers.TryAdd(method, callees);
        }

        return callees;
    }

    private static ImmutableArray<IMethodSymbol> FindCallees(IMethodSymbol method, Compilation compilation)
    {
        // A function of another assembly has no body here, and what it calls cannot call back
        if (!SuspensionAnalysis.TryGetReachableBodies(method, alsoKernels: true, compilation, out var bodies))
        {
            return ImmutableArray<IMethodSymbol>.Empty;
        }

        var callees = ImmutableArray.CreateBuilder<IMethodSymbol>();
        var added = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        foreach (var site in DirectCallees.Of(bodies, TypeArgumentMap.Of(method), compilation))
        {
            var callee = SuspensionAnalysis.ToCanonicalDefinitionPart(site.Callee.GetConstructedReducedFrom() ?? site.Callee);
            var definition = DeviceFunctionEffects.GetDefinition(callee);
            if (callee.MethodKind != MethodKind.LocalFunction &&
                !DeviceFunctionBodies.IsDefaultStructConstructor(definition) &&
                !SuspensionAnalysis.IsAutoPropertyAccessor(definition) &&
                added.Add(callee))
            {
                callees.Add(callee);
            }
        }

        return callees.ToImmutable();
    }
}
