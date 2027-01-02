namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Which <c>using</c> statements of a body keep the C# order of their initializers across a split: those the split pass
/// of the IR wrote out (<see cref="IrSplitLoweringPass"/>). The analyzer reports the others (CURI0003), and the
/// lowering stops at them (<see cref="ThrowIfAny"/>): both ask this type, on the output of the same pass.
/// </summary>
/// <remarks>
/// Only a block barrier, or a call that suspends, in the resources of a <c>using</c> statement is asked for. The syntax
/// passes lower a <c>using</c> declaration as they lower a plain one, and a warp collective anywhere as before.
/// </remarks>
internal sealed class UsingSplitDecision
{
    private static readonly SyntaxAnnotation s_written = new("CuriusUsingWritten");

    private readonly ImmutableHashSet<TextSpan> _left;
    private readonly bool _isUnknown;

    // The first split in the resources of a using that was left, and the tree it is in
    private TextSpan? _firstSplit;
    private int _treeOrdinal = -1;

    private UsingSplitDecision(ImmutableHashSet<TextSpan> left, bool isUnknown)
    {
        _left = left;
        _isUnknown = isUnknown;
    }

    /// <summary>The decision for a body whose lowering failed: every <c>using</c> counts as left.</summary>
    public static UsingSplitDecision Unknown { get; } = new(ImmutableHashSet<TextSpan>.Empty, isUnknown: true);

    /// <summary>Marks a <c>using</c> statement that the split pass of the IR wrote out.</summary>
    public static UsingStatementSyntax MarkWritten(UsingStatementSyntax node) =>
        node.WithAdditionalAnnotations(s_written);

    /// <summary>Reads the decision from <paramref name="rewritten"/>, the output of the split pass of the IR.</summary>
    public static UsingSplitDecision Read(BlockSyntax rewritten, int treeOrdinal)
    {
        var left = ImmutableHashSet.CreateBuilder<TextSpan>();
        var isUnknown = false;
        TextSpan? firstSplit = null;
        foreach (var node in rewritten.DescendantNodes())
        {
            if (FindBarrierInResources(node) is not { } split || node.HasAnnotation(s_written))
            {
                continue;
            }

            firstSplit ??= IrSyntaxIndex.OriginalSpanOf(split, treeOrdinal);

            if (IrSyntaxIndex.OriginalSpanOf(node, treeOrdinal) is { } span)
            {
                left.Add(span);
            }
            else
            {
                isUnknown = true;
            }
        }

        return new UsingSplitDecision(left.ToImmutable(), isUnknown)
        {
            _firstSplit = firstSplit,
            _treeOrdinal = treeOrdinal
        };
    }

    /// <summary>Whether <paramref name="using"/>, a statement of the source, was left to the syntax passes.</summary>
    public bool IsLeft(StatementSyntax @using) => _isUnknown || _left.Contains(@using.Span);

    /// <summary>
    /// Stops the lowering at a <c>using</c> that was left: the syntax passes would break the C# order.
    /// </summary>
    public void ThrowIfAny()
    {
        if (_isUnknown || !_left.IsEmpty)
        {
            throw new UsingSplitException(_firstSplit, _treeOrdinal);
        }
    }

    /// <summary>
    /// Whether <paramref name="split"/>, a block barrier or a call that suspends, is in the resources of
    /// <paramref name="node"/>, a <c>using</c> statement.
    /// </summary>
    public static bool IsInResources(SyntaxNode node, TextSpan split) =>
        node is UsingStatementSyntax @using && !@using.Statement.Span.Contains(split);

    // The same condition as IsInResources, on the annotated splits: a lowered tree has no spans to compare
    private static SyntaxNode? FindBarrierInResources(SyntaxNode node)
    {
        if (node is UsingStatementSyntax @using &&
            (@using.Declaration ?? (SyntaxNode?)@using.Expression) is { } resources)
        {
            foreach (var inner in resources.DescendantNodesAndSelf())
            {
                if (inner is InvocationExpressionSyntax call &&
                    (BarrierHelper.IsSuspendingCall(call) || BarrierHelper.IsBlockBarrier(call)))
                {
                    return call;
                }
            }
        }

        return null;
    }
}

/// <summary>
/// A split in the resources of a <c>using</c> that the lowering cannot keep in the C# order: a limit of Curius that is
/// reported as CURI0003 at the split, not as an internal error.
/// </summary>
internal sealed class UsingSplitException(TextSpan? split, int treeOrdinal) : InvalidOperationException(
    "The initializers of a using hold a barrier that the split pass cannot keep in order.")
{
    /// <summary>The place of the split in <paramref name="compilation"/>, when it is known.</summary>
    public Location? FindLocation(Compilation compilation)
    {
        var trees = SemanticModelExtensions.GetSyntaxTrees(compilation);
        return split is { } span && treeOrdinal >= 0 && treeOrdinal < trees.Length
            ? Location.Create(trees[treeOrdinal], span)
            : null;
    }
}
