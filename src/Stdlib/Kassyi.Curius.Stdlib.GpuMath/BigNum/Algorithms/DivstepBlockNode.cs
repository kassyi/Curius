namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The transform-domain node at the block width <c>W = T</c>, for the work between blocks: the transforms of the block
/// matrix <c>M</c> kept in slots 0-3, its apply to the next window, and the full products <c>M (f_p; g_p)</c> of pieces
/// of <c>f</c> and <c>g</c>.
/// </summary>
/// <remarks>
/// The same kernels and fault rules as the tree levels (<see cref="DivstepNodeLevel"/>), with the transform length
/// <c>m(T)</c>. Scheduling, shrinking, the identity check and the format of <c>f</c> and <c>g</c> belong to the caller.
/// </remarks>
internal sealed class DivstepBlockNode : IDisposable
{
    private readonly GpuWorkspace _workspace;
    private readonly GpuBigUInt[] _transposeTarget = new GpuBigUInt[3];
    private readonly DivstepFinishScratch? _scratch;
    private readonly DivstepNodeLevel? _node;
    private readonly GpuBigUInt _zero;

    /// <summary>Creates the node of <paramref name="blockSteps"/> = <c>T</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="blockSteps"/> is not a power of two of at least
    /// 64, or has no transform length (<see cref="DivstepTreeShape.TransformLength"/>); checked before any allocation.</exception>
    public DivstepBlockNode(GpuWorkspace workspace, int blockSteps)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (blockSteps < DivstepTreeShape.MinSubtreeSteps || (blockSteps & (blockSteps - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(blockSteps), blockSteps, "The block steps must be a power of two of at least 64.");
        }

        var m = DivstepTreeShape.TransformLength(blockSteps);
        _workspace = workspace;
        BlockSteps = blockSteps;
        var tiles = Math.Max(DivstepNodeLevel.FinishTilesFor(blockSteps), 2 * DivstepNodeLevel.Tiles(PieceWords));
        try
        {
            for (var q = 0; q < 3; q++)
            {
                _transposeTarget[q] = new GpuBigUInt(workspace, DivstepNodeLevel.Slots * m);
            }

            _scratch = new DivstepFinishScratch(workspace, tiles);
            Fault = new GpuBigUInt(workspace, 1);
            _zero = new GpuBigUInt(workspace, 2);
            _node = new DivstepNodeLevel(workspace, blockSteps, _transposeTarget, _scratch, Fault, m);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Gets <c>T</c>.</summary>
    public int BlockSteps { get; }

    /// <summary>Gets the words of an entry of the block matrix, <c>T / 32 + 1</c>.</summary>
    public int EntryWords => (BlockSteps / 32) + 1;

    /// <summary>Gets the words of a row of <see cref="ApplyWindow"/>, <c>T / 32</c>.</summary>
    public int WindowWords => BlockSteps / 32;

    /// <summary>Gets the words of a row of <see cref="ProductPiece"/>, <c>2T / 32 + 1</c>.</summary>
    public int PieceWords => (2 * BlockSteps / 32) + 1;

    /// <summary>Gets the fault word: nonzero after a check failed; sticky until <see cref="ClearFault"/>.</summary>
    public GpuBigUInt Fault { get; }

    /// <summary>Gets the node level.</summary>
    internal DivstepNodeLevel Node => _node ?? throw new ObjectDisposedException(nameof(DivstepBlockNode));

    /// <summary>Clears the fault word (a stream-ordered memset; not inside a capture).</summary>
    public void ClearFault() => Fault.Clear();

    /// <summary>The transforms of the 4 entries of <paramref name="matrix"/> (<see cref="EntryWords"/> words each,
    /// two's complement, row-major) into slots 0-3, kept for the applies and pieces that follow.</summary>
    public void ForwardMatrix(GpuBigUInt matrix)
    {
        ThrowIfTooShort(matrix, 4 * EntryWords, nameof(matrix));
        Node.LoadLeft(matrix, 0);
    }

    /// <summary>
    /// The apply <c>A(0, T, 2T)</c>: rows <c>((M X) / 2^T) mod 2^T</c> of the low <c>2T</c> bits <c>X</c> of
    /// <c>(f, g)</c> into <paramref name="destination"/> (f at word 0, g at <see cref="WindowWords"/>); a nonzero bit of
    /// <c>M X</c> below <c>T</c> sets the fault word.
    /// </summary>
    /// <param name="f">The words of <c>f</c>; past them <c>f</c> continues with copies of its sign (two's complement) or zeros.</param>
    /// <param name="g">The words of <c>g</c>.</param>
    /// <param name="signs">Word 0 the sign of <c>f</c>, word 1 that of <c>g</c> (nonzero: negative), read for
    /// <see cref="DivstepOperandForm.SignMagnitude"/>: both halves of the window then carry the sign, so no negation
    /// pass is needed.</param>
    /// <param name="form">The form of <paramref name="f"/> and <paramref name="g"/>.</param>
    /// <param name="destination">At least <c>2 T / 32</c> words.</param>
    public void ApplyWindow(GpuBigUInt f, GpuBigUInt g, GpuBigUInt signs, DivstepOperandForm form, GpuBigUInt destination)
    {
        ThrowIfTooShort(destination, 2 * WindowWords, nameof(destination));
        var node = Node;
        var rows = Rows(f, g, signs, form);
        node.UnpackRows(rows, 0, node.LowWords, node.WindowWords - node.LowWords, 4);
        node.Transform(4, 4, inverse: false);
        node.Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);
        node.Transform(4, 4, inverse: true);
        node.FinishApply(destination, 0);
    }

    /// <summary>
    /// The piece <paramref name="piece"/> of the product: the two rows <c>M_r0 f_p + M_r1 g_p</c> in full, with
    /// <c>f_p = sign(f) ((|f| &gt;&gt; p T) mod 2^T)</c>, two's complement in <see cref="PieceWords"/> words each, row 1 at
    /// <see cref="PieceWords"/>. The caller adds the rows of every piece at word offset <c>p T / 32</c>.
    /// </summary>
    public void ProductPiece(int piece, GpuBigUInt f, GpuBigUInt g, GpuBigUInt signs, GpuBigUInt destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(piece);

        // The kernel indexes the words of the piece as int: its last word must stay an int.
        if (((long)piece + 1) * WindowWords > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(piece), piece, "The words of this piece pass int.MaxValue.");
        }

        ThrowIfTooShort(destination, 2 * PieceWords, nameof(destination));
        var node = Node;
        var rows = Rows(f, g, signs, DivstepOperandForm.SignMagnitude);
        node.UnpackRows(rows, piece * WindowWords, WindowWords, 0, 4);
        node.Transform(4, 4, inverse: false);
        node.Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);
        node.Transform(4, 4, inverse: true);
        node.Finish(
            outputs: 2, loSlot: 4, loStride: 2, hiSlot: -1, hiStride: 0, shiftLimbs: 0,
            tiles: DivstepNodeLevel.Tiles(PieceWords), destination, outBase: 0, outFirst: 0, outWords: PieceWords,
            outStride: PieceWords, checkWords: 0);
    }

    /// <summary>Runs every kernel once on zeros, outside a capture, then clears the fault word. Slots 0-3 are zero
    /// afterwards: call <see cref="ForwardMatrix"/> again.</summary>
    public void WarmUp()
    {
        using var matrix = new GpuBigUInt(_workspace, 4 * EntryWords);
        using var window = new GpuBigUInt(_workspace, 2 * WindowWords);
        using var pieces = new GpuBigUInt(_workspace, 2 * PieceWords);
        ForwardMatrix(matrix);
        ApplyWindow(_zero, _zero, _zero, DivstepOperandForm.TwosComplement, window);
        ProductPiece(0, _zero, _zero, _zero, pieces);
        ClearFault();
    }

    private DivstepRowSource Rows(GpuBigUInt f, GpuBigUInt g, GpuBigUInt signs, DivstepOperandForm form)
    {
        if (form == DivstepOperandForm.SignMagnitude)
        {
            ThrowIfTooShort(signs, 2, nameof(signs));
        }

        return new DivstepRowSource(f, g, 0, 0, f.NumWords, g.NumWords, form, signs, _zero, 0);
    }

    private static void ThrowIfTooShort(GpuBigUInt buffer, int words, string name)
    {
        if (buffer.NumWords < words)
        {
            throw new ArgumentException($"The buffer needs at least {words} words; it has {buffer.NumWords}.", name);
        }
    }

    /// <summary>Frees the buffers; the caller guarantees that no work is in flight.</summary>
    public void Dispose()
    {
        // A constructor that failed part way leaves the later members unset: disposing a default buffer does nothing
        _node?.Dispose();
        _scratch?.Dispose();
        foreach (var buffer in _transposeTarget)
        {
            buffer.Dispose();
        }

        Fault.Dispose();
        _zero.Dispose();
    }
}
