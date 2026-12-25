namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds ref structs, <c>ref</c> locals, changed by-value ref struct parameters, <c>foreach (ref ...)</c> variables,
/// stack pointers (CURI0039 / CURI0041), and iterator locals (CURI0072) that cross a state-machine split point.
/// </summary>
internal static class CrossBarrierLocals
{
    /// <summary>
    /// The one preparation of the analyzer (CURI0039, CURI0041, CURI0072) and of the finder that picks the CPU model.
    /// </summary>
    /// <param name="declaration">The kernel or device function.</param>
    /// <param name="semanticModel">The semantic model of <paramref name="declaration"/>.</param>
    /// <param name="flow">The flow graph of <paramref name="declaration"/> if the caller has one already.</param>
    public static ImmutableArray<CrossBarrierLocal> Find(
        MethodDeclarationSyntax declaration,
        SemanticModel semanticModel,
        MethodFlowGraph? flow = null)
    {
        if (declaration.Body == null && declaration.ExpressionBody == null)
        {
            return ImmutableArray<CrossBarrierLocal>.Empty;
        }

        var compilation = semanticModel.Compilation;
        var hasSplitPoint = false;
        var trackedLocals = ImmutableArray.CreateBuilder<TrackedLocalInfo>();
        var pointerLocals = ImmutableArray.CreateBuilder<(VariableDeclaratorSyntax Declarator, ILocalSymbol Symbol)>();

        foreach (var node in RemovedCalls.DescendantNodesThatRun(declaration, semanticModel))
        {
            switch (node)
            {
                case VariableDeclaratorSyntax declarator when
                    KernelConstructChecks.TryClassifyLocalVariableDeclarator(declarator, semanticModel,
                        out var tracked, out var isPointer):
                    if (isPointer)
                    {
                        pointerLocals.Add((declarator, tracked.Symbol));
                    }
                    else
                    {
                        trackedLocals.Add(tracked);
                    }

                    break;
                case InvocationExpressionSyntax invocation when !hasSplitPoint &&
                    semanticModel.GetSymbol(invocation) is IMethodSymbol callee:
                    hasSplitPoint = SyncIntrinsicClassifier.Classify(callee).SplitsStateMachine ||
                                    SuspensionAnalysis.IsSuspendingFunction(callee, compilation);
                    break;
            }
        }

        if (!hasSplitPoint && declaration.GetBodyNode() is { } body)
        {
            hasSplitPoint = DirectCallees.Of([body], TypeArgumentMap.None, compilation)
                .AsStackEnumerable()
                .Any((Model: semanticModel, Compilation: compilation), static (site, state) =>
                    !DirectCallees.IsMethodGroupSite(site.Site, site.Callee, state.Model) &&
                    SuspensionAnalysis.IsSuspendingFunction(site.Callee, state.Compilation));
        }

        if (!hasSplitPoint)
        {
            return ImmutableArray<CrossBarrierLocal>.Empty;
        }

        flow ??= new MethodFlowGraph(semanticModel, declaration);
        return FindCore(declaration, semanticModel, flow, trackedLocals, pointerLocals);
    }

    private static ImmutableArray<CrossBarrierLocal> FindCore(
        MethodDeclarationSyntax method,
        SemanticModel semanticModel,
        MethodFlowGraph flow,
        ImmutableArray<TrackedLocalInfo>.Builder trackedLocals,
        IReadOnlyList<(VariableDeclaratorSyntax Declarator, ILocalSymbol Symbol)> pointerLocals)
    {
        var results = ImmutableArray.CreateBuilder<CrossBarrierLocal>();
        AddRefForEachAroundSplit(method, semanticModel, results);
        StackPointerProvenance.CollectStackPointerLocals(method, semanticModel, pointerLocals, trackedLocals);

        // The tracked locals, then the by-value ref struct parameters
        var variables = ImmutableArray.CreateBuilder<ISymbol>(trackedLocals.Count);
        foreach (var local in trackedLocals)
        {
            variables.Add(local.Symbol);
        }

        AddTrackedParameters(method, semanticModel, variables);
        var hasBuffer = pointerLocals.Count > 0 && PointerOutsideFrame.HasBuffer(method, semanticModel);
        if ((variables.Count == 0 && !hasBuffer) || !flow.TryGetLiveness(out var graph, out var liveness))
        {
            return results.ToImmutable();
        }

        var liveAcrossSplit = CrossBarrierLiveness.FindLiveAcrossSplit(graph, liveness, variables);
        for (var i = trackedLocals.Count; i < variables.Count; i++)
        {
            if (liveAcrossSplit[i])
            {
                results.Add(new CrossBarrierLocal(
                    variables[i].Locations[0],
                    CuriusDiagnostics.CrossBarrierRefStructProhibited,
                    variables[i].Name));
            }
        }

        for (var i = 0; i < trackedLocals.Count; i++)
        {
            if (!liveAcrossSplit[i])
            {
                continue;
            }

            var tracked = trackedLocals[i];
            if (tracked.IsRefLikeOrRef)
            {
                results.Add(new CrossBarrierLocal(
                    tracked.Declarator.Identifier.GetLocation(),
                    CuriusDiagnostics.CrossBarrierRefStructProhibited,
                    tracked.IdentifierText));
            }
            else if (tracked.IsLocalPointer)
            {
                results.Add(new CrossBarrierLocal(
                    tracked.Declarator.Identifier.GetLocation(),
                    CuriusDiagnostics.CrossBarrierLocalPointerProhibited,
                    tracked.IdentifierText));
            }
            else if (tracked.IsIteratorLocal)
            {
                results.Add(new CrossBarrierLocal(
                    tracked.Declarator.Identifier.GetLocation(),
                    CuriusDiagnostics.IteratorBodyConstructNotSupported,
                    tracked.IdentifierText));
            }
        }

        if (hasBuffer)
        {
            AddPointersOutsideFrame(semanticModel, graph, liveness, pointerLocals, results);
        }

        return results.ToImmutable();
    }

    // CURI0041 at a pointer that holds the fixed-size buffer of a ref struct that the frame cannot keep, unless the
    // pointer is reported already
    private static void AddPointersOutsideFrame(
        SemanticModel semanticModel,
        SplicedFlowGraph graph,
        LivenessRecorder liveness,
        IReadOnlyList<(VariableDeclaratorSyntax Declarator, ILocalSymbol Symbol)> pointerLocals,
        ImmutableArray<CrossBarrierLocal>.Builder results)
    {
        var pointers = ImmutableArray.CreateBuilder<ISymbol>(pointerLocals.Count);
        foreach (var (_, symbol) in pointerLocals)
        {
            pointers.Add(symbol);
        }

        var held = CrossBarrierLiveness.FindValueLiveAcrossSplit(graph, liveness, pointers,
            (value, holds) => PointerOutsideFrame.IsSource(value, semanticModel, holds));
        for (var i = 0; i < held.Length; i++)
        {
            var identifier = pointerLocals[i].Declarator.Identifier;
            if (held[i] && !results
                    .AsStackEnumerable()
                    .Any(identifier.GetLocation(), static (local, location) => local.Location.Equals(location)))
            {
                results.Add(new CrossBarrierLocal(identifier.GetLocation(),
                    CuriusDiagnostics.CrossBarrierLocalPointerProhibited, identifier.ValueText));
            }
        }
    }

    // CURI0039 at the variable of a foreach (ref ...) whose loop has a barrier or a call that suspends in it: the loop
    // walks its source, a span or a temporary of one, across the split, which the state machine cannot keep in its
    // frame, so the variable is held across the split like a ref local that is live there (#1657)
    private static void AddRefForEachAroundSplit(
        MethodDeclarationSyntax method,
        SemanticModel semanticModel,
        ImmutableArray<CrossBarrierLocal>.Builder results)
    {
        foreach (var node in method.DescendantNodes(static n =>
                     n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            if (node is ForEachStatementSyntax loop &&
                RefForEachSplit.IsRefLoop(loop) &&
                RefForEachSplit.HoldsSplitPoint(loop, semanticModel))
            {
                results.Add(new CrossBarrierLocal(
                    loop.Identifier.GetLocation(),
                    CuriusDiagnostics.CrossBarrierRefStructProhibited,
                    loop.Identifier.ValueText));
            }
        }
    }

    // The parameters that the liveness follows (LivenessRecorder.IsTrackedParameter); the location of each is its
    // identifier
    private static void AddTrackedParameters(
        MethodDeclarationSyntax methodDeclaration,
        SemanticModel semanticModel,
        ImmutableArray<ISymbol>.Builder variables)
    {
        if (semanticModel.GetDeclaredSymbol<IMethodSymbol>(methodDeclaration) is not { } method)
        {
            return;
        }

        method.Parameters
            .AsStackEnumerable()
            .Where(LivenessRecorder.IsTrackedParameter)
            .Select(static ISymbol (p) => p)
            .AddTo(variables);
    }
}
