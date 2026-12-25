namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The jumps of a body that can go back to code that already ran, other than the next pass of a loop statement: a
/// <c>goto</c> to a label in front of it, and the <c>goto case</c> and <c>goto default</c> of a switch.
/// </summary>
/// <remarks>
/// [WHY] Every cycle of a body has a step that goes back in the source. It starts the next pass of a loop statement or is one of
/// these jumps, so a cycle through a point runs through the body of a loop statement around the point, or takes a jump whose
/// extent holds the point (<see cref="CanReturnTo"/>).
/// </remarks>
internal sealed class JumpsBack
{
    /// <summary>The jumps of a body that has none.</summary>
    public static readonly JumpsBack None = new([], []);

    private readonly HashSet<GotoStatementSyntax> _jumps;
    private readonly ImmutableArray<TextSpan> _extents;

    private JumpsBack(HashSet<GotoStatementSyntax> jumps, ImmutableArray<TextSpan> extents)
    {
        _jumps = jumps;
        _extents = extents;
    }

    /// <summary>Finds the jumps of <paramref name="body"/>, outside the callables written in it.</summary>
    public static JumpsBack Find(BlockSyntax body)
    {
        var jumps = new HashSet<GotoStatementSyntax>();
        var extents = ImmutableArray.CreateBuilder<TextSpan>();
        // The first label of each name in front of the point of the walk, which follows the source. [WHY] Lists of their own
        // may hold labels of one name; the first one gives the widest extent, and a jump too many misses a report at most
        var labels = new Dictionary<string, int>();
        foreach (var node in body.DescendantNodes(static n => !CallableSyntax.IsNestedCallable(n)))
        {
            if (node is LabeledStatementSyntax label)
            {
                if (!labels.ContainsKey(label.Identifier.ValueText))
                {
                    labels.Add(label.Identifier.ValueText, label.SpanStart);
                }
            }
            else if (node is GotoStatementSyntax jump && FindExtent(jump, labels) is { } extent)
            {
                jumps.Add(jump);
                extents.Add(extent);
            }
        }

        return jumps.Count == 0 ? None : new JumpsBack(jumps, extents.ToImmutable());
    }

    /// <summary>Whether <paramref name="jump"/> is one of the jumps.</summary>
    public bool Contains(GotoStatementSyntax jump) => _jumps.Contains(jump);

    /// <summary>Whether a cycle through one of the jumps can run <paramref name="node"/> again.</summary>
    public bool CanReturnTo(SyntaxNode node) =>
        _extents.AsStackEnumerable().Any(node.SpanStart, static (extent, start) => extent.Contains(start));

    // What a jump can run again: from the label to the jump, or the whole switch; null for a jump that only goes on
    private static TextSpan? FindExtent(GotoStatementSyntax jump, Dictionary<string, int> labels)
    {
        if (!jump.IsKind(SyntaxKind.GotoStatement))
        {
            return ReconvergenceSyntax.EnclosingSwitch(jump)?.Span;
        }

        return jump.Expression is IdentifierNameSyntax name && labels.TryGetValue(name.Identifier.ValueText, out var start)
            ? TextSpan.FromBounds(start, jump.Span.End)
            : null;
    }
}
