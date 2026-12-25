namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The warp collectives of one method on the CPU paths that name a mask, and its calls of device functions that reach a
/// collective: the calls that need the pass of every loop around them (<see cref="WarpIterationKeyInserter"/>).
/// </summary>
internal sealed class WarpRendezvousCalls
{
    /// <summary>The calls of a body that has none.</summary>
    public static readonly WarpRendezvousCalls None = new([], -1);

    private readonly HashSet<TextSpan> _callSpans;
    private readonly int _treeOrdinal;

    private WarpRendezvousCalls(HashSet<TextSpan> callSpans, int treeOrdinal)
    {
        _callSpans = callSpans;
        _treeOrdinal = treeOrdinal;
    }

    /// <summary>Whether there is a call.</summary>
    public bool Any => _callSpans.Count > 0;

    /// <summary>Finds the calls of <paramref name="body"/>, outside the callables written in it.</summary>
    /// <param name="body">The block or the expression body of a kernel or device function in the source.</param>
    /// <param name="semanticModel">The model of the tree of <paramref name="body"/>.</param>
    /// <param name="onStack">Whether the callees are answered for the CPU stack models.</param>
    public static WarpRendezvousCalls Find(SyntaxNode body, SemanticModel semanticModel, bool onStack)
    {
        var spans = CollectCallSpans(body, semanticModel, onStack);
        return spans.Count == 0
            ? None
            : new WarpRendezvousCalls(spans,
                SemanticModelExtensions.GetSyntaxTreeOrdinal(semanticModel.Compilation, body.SyntaxTree));
    }

    /// <summary>
    /// Whether <paramref name="call"/>, a node of the lowered body, is one of the calls: a collective or a call of
    /// a device function that reaches one. The lowered node is found by the original span it keeps.
    /// </summary>
    public bool Contains(InvocationExpressionSyntax call)
    {
        if (_callSpans.Count == 0)
        {
            return false;
        }

        foreach (var annotation in call.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind))
        {
            if (LoweringAnnotations.TryParseOriginalSpanData(
                    annotation.Data,
                    out var start,
                    out var length,
                    out var treeOrdinal,
                    out _) &&
                treeOrdinal == _treeOrdinal &&
                _callSpans.Contains(new TextSpan(start, length)))
            {
                return true;
            }
        }

        return false;
    }

    // The collectives of the body, and the calls of the device functions that reach one, outside nested callables
    private static HashSet<TextSpan> CollectCallSpans(
        SyntaxNode body,
        SemanticModel semanticModel,
        bool onStack)
    {
        var spans = new HashSet<TextSpan>();
        var compilation = semanticModel.Compilation;
        foreach (var node in RemovedCalls.DescendantNodesThatRun(
                     body,
                     semanticModel,
                     static (n, model) => CallableSyntax.IsNestedCallable(n) && !IsMacroBody(n, model)))
        {
            if (node is not InvocationExpressionSyntax invocation ||
                semanticModel.GetSymbol(invocation) is not IMethodSymbol callee)
            {
                continue;
            }

            if (IsRendezvousCallee(callee, compilation, onStack))
            {
                spans.Add(invocation.Span);
            }
        }

        return spans;
    }

    /// <summary>
    /// Whether <paramref name="callee"/> is a warp collective that names a mask or a device function that reaches a
    /// collective. <c>Warp.ActiveMask()</c> itself is not one: it waits for no lane, so it has no exited lane to check and
    /// needs no iteration key.
    /// </summary>
    public static bool IsRendezvousCallee(IMethodSymbol callee, Compilation compilation, bool onStack)
    {
        var sync = SyncIntrinsicClassifier.Classify(callee);
        if (sync.Kind == SyncIntrinsicKind.WarpShuffle)
        {
            return sync.Shuffle != WarpShuffleKind.ActiveMask;
        }

        var function = callee.ReducedFrom ?? callee;
        return function is { MethodKind: MethodKind.Ordinary } &&
               function.OriginalDefinition.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
               (onStack
                   ? SuspensionAnalysis.ReachesWarpShuffleOnStack(function, compilation)
                   : SuspensionAnalysis.ReachesWarpShuffle(function, compilation));
    }

    /// <summary>
    /// Marks the calls of <paramref name="lowered"/>, a stack body, that have no iteration key: a collective or a call that
    /// reaches one, written in a local function or a lambda that the lowering left in place. Nothing tells in which pass
    /// they run, so the lanes meet there without the check of the lanes that have exited.
    /// </summary>
    /// <param name="lowered">The body after <see cref="WarpIterationKeyInserter"/>.</param>
    /// <param name="semanticModel">The model of the tree of the source.</param>
    public static BlockSyntax MarkUnkeyedCalls(BlockSyntax lowered, SemanticModel semanticModel)
    {
        var calls = new List<InvocationExpressionSyntax>();
        foreach (var node in lowered.DescendantNodes())
        {
            if (node is InvocationExpressionSyntax call &&
                !WarpIterationKeys.TryGet(call, out _) &&
                semanticModel.GetSymbol(call) is IMethodSymbol callee &&
                IsRendezvousCallee(callee, semanticModel.Compilation, onStack: true))
            {
                calls.Add(call);
            }
        }

        return calls.Count == 0
            ? lowered
            : lowered.ReplaceNodes(calls, static (_, call) => WarpIterationKeys.AnnotateUnknown(call));
    }

    // The lambda of a Gpu.ForUnroll or the like, whose body is written in place where the macro is called
    private static bool IsMacroBody(SyntaxNode node, SemanticModel semanticModel) =>
        node is LambdaExpressionSyntax lambda &&
        lambda.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } } &&
        semanticModel.GetSymbol(invocation) is IMethodSymbol callee &&
        GpuMacroClassifier.Classify(callee) is { HasBody: true } macro &&
        macro.GetBody(invocation.ArgumentList.Arguments) == lambda;
}
