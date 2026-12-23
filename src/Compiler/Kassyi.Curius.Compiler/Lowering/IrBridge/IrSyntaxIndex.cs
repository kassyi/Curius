using Kassyi.Curius.Compiler.Ir;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The syntax of one statement of the prepared body by the span of the source it stands for, so that a node of the IR
/// finds the syntax to copy (<see cref="IrLoweredSyntaxPrinter"/>).
/// </summary>
/// <remarks>
/// The key is the original span of a node (its <see cref="LoweringAnnotations.OriginalSpanAnnotationKind"/>
/// annotation), in the tree of the method and outside any inlined copy. Of several nodes with one span (an argument and
/// its expression), the innermost is kept, as <see cref="SyntaxNode.FindNode"/> picks it: the expression an operation
/// stands for. An implicit conversion has the span of its operand and so finds the operand, which is right: the emitter
/// writes the conversion from the context. What replaced a parameter of a macro lambda stands for the reference to the
/// parameter (<see cref="LoweringAnnotations.MacroParameterSpanAnnotationKind"/>).
/// </remarks>
internal sealed class IrSyntaxIndex
{
    private readonly Dictionary<TextSpan, SyntaxNode> _nodes;
    private readonly int _treeOrdinal;

    private IrSyntaxIndex(Dictionary<TextSpan, SyntaxNode> nodes, int treeOrdinal)
    {
        _nodes = nodes;
        _treeOrdinal = treeOrdinal;
    }

    /// <summary>Indexes the nodes of <paramref name="statement"/> once.</summary>
    /// <param name="statement">A statement of the prepared body.</param>
    /// <param name="treeOrdinal">The ordinal of the tree of the method in the compilation.</param>
    public static IrSyntaxIndex Build(StatementSyntax statement, int treeOrdinal)
    {
        var nodes = new Dictionary<TextSpan, SyntaxNode>();
        // Outer nodes come first, so that an inner node of the same span replaces them
        foreach (var node in statement.DescendantNodesAndSelf())
        {
            if (OriginalSpanOf(node, treeOrdinal) is { } span)
            {
                nodes[span] = node;
            }

            foreach (var parameterSpan in MacroParameterSpansOf(node, treeOrdinal))
            {
                nodes[parameterSpan] = node;
            }
        }

        return new IrSyntaxIndex(nodes, treeOrdinal);
    }

    /// <summary>The syntax of <paramref name="source"/>, when the statement has one.</summary>
    public bool TryGet(IrSource source, [NotNullWhen(true)] out SyntaxNode? node)
    {
        node = null;
        return source.Region == 0 && source.TreeOrdinal == _treeOrdinal && _nodes.TryGetValue(source.Span, out node);
    }

    /// <summary>
    /// The original span of <paramref name="node"/> in the tree <paramref name="treeOrdinal"/>, outside any inlined
    /// copy; <see langword="null"/> when it has none.
    /// </summary>
    public static TextSpan? OriginalSpanOf(SyntaxNode node, int treeOrdinal)
    {
        foreach (var annotation in node.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind))
        {
            if (TryReadSpan(annotation, treeOrdinal, out var span))
            {
                return span;
            }
        }

        return null;
    }

    /// <summary>
    /// The original spans of the references to macro parameters that <paramref name="node"/> replaces: one per macro,
    /// since the context argument of a nested macro may be the context parameter of the macro around it.
    /// </summary>
    public static ImmutableArray<TextSpan> MacroParameterSpansOf(SyntaxNode node, int treeOrdinal)
    {
        if (!node.HasAnnotations(LoweringAnnotations.MacroParameterSpanAnnotationKind))
        {
            return ImmutableArray<TextSpan>.Empty;
        }

        var spans = ImmutableArray.CreateBuilder<TextSpan>();
        foreach (var annotation in node.GetAnnotations(LoweringAnnotations.MacroParameterSpanAnnotationKind))
        {
            if (TryReadSpan(annotation, treeOrdinal, out var span))
            {
                spans.Add(span);
            }
        }

        return spans.ToImmutable();
    }

    private static bool TryReadSpan(SyntaxAnnotation annotation, int treeOrdinal, out TextSpan span)
    {
        span = default;
        if (!LoweringAnnotations.TryParseOriginalSpanData(annotation.Data, out var start, out var length, out var tree,
                out var region) ||
            region != 0 || (tree != treeOrdinal && tree >= 0))
        {
            return false;
        }

        span = new TextSpan(start, length);
        return true;
    }
}
