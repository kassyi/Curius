namespace Kassyi.Curius.Compiler.Transpiler.Frames;

/// <summary>
/// Names the array value (a collection expression, a <c>stackalloc</c>, an array creation) whose storage is a member of
/// the frame: the place of the value in the user's source and the region of the copy that holds it.
/// </summary>
/// <remarks>
/// [WHY] Not the syntax node. The frame is decided on the lowered body (<see cref="LoweredFrameBuilder.BuildNative"/>),
/// and <see cref="ResumeLocalEmitter.Separate"/> rewrites the nodes of that body before the writer visits it, so the
/// writer finds the node again by the place that every lowering pass keeps in its original-span annotation
/// (<see cref="LoweringAnnotations.OriginalSpanAnnotationKind"/>). The copies that an expansion makes of one node differ
/// in their region, so each copy has a storage of its own.
/// </remarks>
/// <param name="TreeOrdinal">The index of the syntax tree in the compilation, or -1 when the annotation has none.</param>
/// <param name="Start">The start of the value in its tree.</param>
/// <param name="Length">The length of the value in its tree.</param>
/// <param name="Region">The region of the copy (0 outside an expansion).</param>
internal readonly record struct StackStorageKey(int TreeOrdinal, int Start, int Length, int Region)
{
    /// <summary>
    /// The key of <paramref name="node"/>, a node of the lowered body or of the user's tree; false when it is neither
    /// annotated nor a node of a tree of <paramref name="compilation"/>.
    /// </summary>
    public static bool TryCreate(SyntaxNode node, Compilation compilation, out StackStorageKey key)
    {
        foreach (var annotation in node.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind))
        {
            if (LoweringAnnotations.TryParseOriginalSpanData(
                    annotation.Data, out var start, out var length, out var treeOrdinal, out var region))
            {
                key = new StackStorageKey(treeOrdinal, start, length, Math.Max(region, 0));
                return true;
            }
        }

        var ordinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, node.SyntaxTree);
        if (ordinal >= 0)
        {
            key = new StackStorageKey(ordinal, node.SpanStart, node.Span.Length, 0);
            return true;
        }

        key = default;
        return false;
    }
}
