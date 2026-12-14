namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// The state of one run of <see cref="KernelBarrierValidator"/>: the method and its analysis context, and what the scan
/// of its body collects for the later checks.
/// </summary>
internal sealed class KernelBarrierScan(
    SyntaxNodeAnalysisContext context,
    MethodDeclarationSyntax method,
    SemanticModel semanticModel,
    bool isKernel,
    MethodFlowGraph flow)
{
    public SyntaxNodeAnalysisContext Context { get; } = context;

    /// <summary>The kernel, or the device function that may suspend.</summary>
    public MethodDeclarationSyntax Method { get; } = method;

    public SemanticModel SemanticModel { get; } = semanticModel;

    /// <summary>Whether <see cref="Method"/> is a kernel rather than a device function.</summary>
    public bool IsKernel { get; } = isKernel;

    /// <summary>The control flow graph of the body and the uniformity analysis on it, shared with the other validators.</summary>
    public MethodFlowGraph Flow { get; } = flow;

    /// <summary>Whether <see cref="Method"/> is a device function that yields (a device iterator).</summary>
    public bool IsDeviceIterator { get; } = !isKernel && IteratorTypeResolver.ContainsDirectYield(method.Body);

    /// <summary>The block barriers and the calls that suspend, in text order.</summary>
    public ImmutableArray<InvocationExpressionSyntax>.Builder Barriers { get; } =
        ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();

    public ImmutableArray<GotoStatementSyntax>.Builder Gotos { get; } = ImmutableArray.CreateBuilder<GotoStatementSyntax>();

    public ImmutableArray<LabeledStatementSyntax>.Builder Labels { get; } =
        ImmutableArray.CreateBuilder<LabeledStatementSyntax>();

    /// <summary>The locals that must not be live across a split point.</summary>
    public ImmutableArray<TrackedLocalInfo>.Builder TrackedLocals { get; } =
        ImmutableArray.CreateBuilder<TrackedLocalInfo>();

    /// <summary>The pointer locals declared in the method, checked for stack provenance when a split point is present.</summary>
    public ImmutableArray<(VariableDeclaratorSyntax Declarator, ILocalSymbol Symbol)>.Builder PointerLocals { get; } =
        ImmutableArray.CreateBuilder<(VariableDeclaratorSyntax Declarator, ILocalSymbol Symbol)>();

    public ImmutableArray<LocalFunctionStatementSyntax>.Builder LocalFunctionsWithBarrier { get; } =
        ImmutableArray.CreateBuilder<LocalFunctionStatementSyntax>();

    /// <summary>
    /// The barriers and barrier-reaching calls that every thread of the block or the grid must reach (CURI0037,
    /// CURI0083), and whether each is a call.
    /// </summary>
    public ImmutableArray<(SyntaxNode Barrier, SyncScope Scope, bool IsCall)>.Builder SyncPoints { get; } =
        ImmutableArray.CreateBuilder<(SyntaxNode Barrier, SyncScope Scope, bool IsCall)>();

    private readonly Dictionary<SyntaxNode, string> _syncPointNames = new();

    internal void RecordSyncPointName(SyntaxNode site, IMethodSymbol callee)
    {
        if (!_syncPointNames.ContainsKey(site))
        {
            _syncPointNames.Add(site, callee.MethodKind switch
            {
                MethodKind.Constructor => callee.ContainingType.Name,
                MethodKind.PropertyGet or MethodKind.PropertySet => callee.AssociatedSymbol?.Name ?? callee.Name,
                _ => callee.Name
            });
        }
    }

    internal string GetBarrierName(SyntaxNode barrier) =>
        _syncPointNames.TryGetValue(barrier, out var name)
            ? name
            : SemanticModel.GetSymbol(barrier)?.Name ?? "";

    /// <summary>
    /// Whether the body has a call that splits the state machine (a barrier, a warp shuffle, a grid sync, a call that
    /// suspends); only then is the control flow graph built for the cross-barrier rules.
    /// </summary>
    public bool HasSplitPoint { get; set; }

    /// <summary>Whether the body contains a <c>goto case</c> or <c>goto default</c> statement.</summary>
    public bool HasSwitchJump { get; set; }
}
