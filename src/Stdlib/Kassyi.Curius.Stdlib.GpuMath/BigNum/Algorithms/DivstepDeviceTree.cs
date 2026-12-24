using Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The device side of the divstep tree of one block: the composes and applies of the segments that follow each host
/// subtree, as fixed kernels over fixed buffers, so that one CUDA graph per segment shape can replay them.
/// </summary>
/// <remarks>
/// <para>
/// A block of <c>T</c> divsteps runs <c>T / S</c> host subtrees of <c>S</c> steps. After subtree <c>t</c> the segment of
/// shape <c>nu = v_2(t + 1)</c> (<see cref="IssueSegment"/>) composes <c>N_1 .. N_nu</c>, each
/// <c>N_j = R L</c> of two <c>N_(j-1)</c> (<c>L</c> the left one, applied first), and applies <c>N_nu</c> to the window
/// <c>X(c - W, 2W)</c>, <c>W = S 2^nu</c>, giving <c>X(c, W) = ((N_nu X) / 2^W) mod 2^W</c> in <see cref="Window"/>
/// (<c>nu</c>); the last shape (<see cref="Levels"/>) composes the block matrix and applies nothing.
/// </para>
/// <para>
/// Stack discipline: <c>N_0</c> of subtree <c>t</c> goes to <c>Matrix(0)</c> when <c>t</c> is even, to
/// <see cref="RightSubtreeMatrix"/> when odd. Compose <c>j</c> reads <c>Matrix(j - 1)</c> and the fresh right
/// (<see cref="RightSubtreeMatrix"/> for <c>j = 1</c>, else <c>Fresh(j - 1)</c>), and writes <c>Fresh(j)</c> for
/// <c>j &lt; nu</c>, <c>Matrix(nu)</c> for <c>j = nu</c>. The apply reads <c>Matrix(nu)</c> and the window of level
/// <c>SourceLevel</c> of the <see cref="Descriptor"/>, <c>v_2(u - 2^nu)</c> with <c>u = t + 1</c>
/// (<see cref="Levels"/> when <c>u = 2^nu</c>).
/// </para>
/// <para>
/// Every value is two's complement: entries of <c>W/32 + 1</c> words, windows of <c>W/32</c> words per row. The fault
/// word is sticky; after a fault the outputs are unspecified but every read stays in range.
/// </para>
/// </remarks>
internal sealed class DivstepDeviceTree : IDisposable
{
    private readonly GpuWorkspace _workspace;
    private readonly DivstepTreeShape _shape;
    private readonly int _levelWords;
    private readonly GpuBigUInt _matrices;
    private readonly GpuBigUInt _windows;
    private readonly GpuBigUInt _resolved;
    private readonly GpuBigUInt[] _transposeTarget = new GpuBigUInt[3];
    private readonly DivstepFinishScratch? _finishScratch;
    private readonly GpuBigUInt _partials;
    private readonly GpuBigUInt _columns;
    private readonly DivstepNodeLevel?[] _nodes;
    private readonly DivstepTiledLevel?[] _tiled;
    private readonly GpuBigUInt[] _matrixViews;
    private readonly GpuBigUInt[] _freshViews;
    private readonly GpuBigUInt[] _windowViews;

    /// <summary>Creates the tree and every buffer of it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The shape is not allowed (<see cref="DivstepTreeShape.Validate"/>);
    /// checked before any allocation.</exception>
    public DivstepDeviceTree(GpuWorkspace workspace, DivstepTreeShape shape)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        shape.Validate();
        _workspace = workspace;
        _shape = shape;
        _levelWords = shape.SubtreeSteps / 32;
        Levels = shape.Levels;
        _nodes = new DivstepNodeLevel?[Levels];
        _tiled = new DivstepTiledLevel?[Levels];
        _matrixViews = new GpuBigUInt[Levels + 1];
        _freshViews = new GpuBigUInt[Levels];
        _windowViews = new GpuBigUInt[Levels + 1];

        var maxM = 0;
        var maxTiles = 0;
        var maxPartials = 1;
        var maxColumns = 1;
        for (var level = 0; level < Levels; level++)
        {
            var bits = shape.EntryBits(level);
            if (shape.IsTiled(level))
            {
                maxPartials = Math.Max(maxPartials, DivstepTiledLevel.PartialWords(bits / 32));
                maxColumns = Math.Max(maxColumns, DivstepTiledLevel.ColumnWords(bits / 32));
            }
            else
            {
                maxM = Math.Max(maxM, DivstepTreeShape.TransformLength(bits));
                maxTiles = Math.Max(maxTiles, DivstepNodeLevel.FinishTilesFor(bits));
            }
        }

        try
        {
            _matrices = new GpuBigUInt(workspace, FreshOffset(Levels));
            _windows = new GpuBigUInt(workspace, WindowOffset(Levels + 1));
            Descriptor = new GpuBigUInt(workspace, 1);
            _resolved = new GpuBigUInt(workspace, 1);
            Fault = new GpuBigUInt(workspace, 1);
            _partials = new GpuBigUInt(workspace, maxPartials);
            _columns = new GpuBigUInt(workspace, maxColumns);
            if (maxM > 0)
            {
                for (var q = 0; q < 3; q++)
                {
                    _transposeTarget[q] = new GpuBigUInt(workspace, DivstepNodeLevel.Slots * maxM);
                }

                _finishScratch = new DivstepFinishScratch(workspace, maxTiles);
            }

            for (var level = 0; level < Levels; level++)
            {
                var bits = shape.EntryBits(level);
                if (shape.IsTiled(level))
                {
                    _tiled[level] = new DivstepTiledLevel(workspace, bits / 32, _partials, _columns, Fault);
                }
                else if (_finishScratch is { } scratch)
                {
                    _nodes[level] = new DivstepNodeLevel(workspace, bits, _transposeTarget, scratch, Fault);
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }

        for (var level = 0; level <= Levels; level++)
        {
            _matrixViews[level] = _matrices.BorrowWords(MatrixOffset(level), 4 * EntryWords(level));
            _windowViews[level] = _windows.BorrowWords(WindowOffset(level), 2 * WindowWords(level));
        }

        for (var level = 1; level < Levels; level++)
        {
            _freshViews[level] = _matrices.BorrowWords(FreshOffset(level), 4 * EntryWords(level));
        }

        RightSubtreeMatrix = _matrices.BorrowWords(RightOffset, 4 * EntryWords(0));
    }

    /// <summary>Gets the levels <c>log2(T / S)</c>: segment shapes 0 .. <see cref="Levels"/>.</summary>
    public int Levels { get; }

    /// <summary>Gets the shape.</summary>
    public DivstepTreeShape Shape => _shape;

    /// <summary>Gets the workspace whose stream the segments are enqueued on.</summary>
    internal GpuWorkspace Workspace => _workspace;

    /// <summary>Gets the matrix <c>N_0</c> of an odd subtree: 4 entries of <c>EntryWords(0)</c> words, row-major.</summary>
    public GpuBigUInt RightSubtreeMatrix { get; }

    /// <summary>Gets the descriptor: one word, <c>SourceLevel</c>, written by the caller before each segment.</summary>
    public GpuBigUInt Descriptor { get; }

    /// <summary>Gets the fault word: nonzero after a check failed; sticky until <see cref="ClearFault"/>.</summary>
    public GpuBigUInt Fault { get; }

    /// <summary>The transform length <c>m(W)</c> of a node level (<see cref="DivstepTreeShape.TransformLength"/>).</summary>
    public static int TransformLength(int entryBits) => DivstepTreeShape.TransformLength(entryBits);

    /// <summary>The words of an entry of level <paramref name="level"/>, <c>S 2^level / 32 + 1</c>.</summary>
    public int EntryWords(int level) => (_levelWords << level) + 1;

    /// <summary>The words of a window row of level <paramref name="level"/>, <c>S 2^level / 32</c>; g at this offset.</summary>
    public int WindowWords(int level) => _levelWords << level;

    /// <summary>The matrix <c>N_level</c>: 4 entries, row-major, <c>EntryWords(level)</c> words each.</summary>
    public GpuBigUInt Matrix(int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, Levels);
        return _matrixViews[level];
    }

    /// <summary>The window <c>X(c, W_level)</c> after a segment of shape <paramref name="level"/>: f, then g at
    /// <c>WindowWords(level)</c>; <c>Window(Levels) = X(0, T)</c> is written by the caller.</summary>
    public GpuBigUInt Window(int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, Levels);
        return _windowViews[level];
    }

    /// <summary>The fresh right matrix <c>Fresh(level)</c>, <c>1 &lt;= level &lt; Levels</c>.</summary>
    internal GpuBigUInt Fresh(int level)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(level, Levels);
        return _freshViews[level];
    }

    /// <summary>Gets the transform-domain level <paramref name="level"/>, or <see langword="null"/> when it is tiled.</summary>
    internal DivstepNodeLevel? Node(int level) => _nodes[level];

    /// <summary>
    /// Gets every buffer the segments write besides the descriptor and the fault word: the matrices and windows, the
    /// resolved level, the scratch and the transform stacks (for tests that fill them with garbage first).
    /// </summary>
    internal List<GpuBigUInt> WorkBuffers()
    {
        var buffers = new List<GpuBigUInt> { _matrices, _windows, _resolved, _partials, _columns };
        if (_finishScratch is { } scratch)
        {
            buffers.Add(scratch.Digits);
            buffers.Add(scratch.Tables);
            buffers.Add(scratch.CarryIns);
            buffers.AddRange(_transposeTarget);
        }

        foreach (var node in _nodes)
        {
            if (node is not null)
            {
                buffers.AddRange(node.StackSlice(0, DivstepNodeLevel.Slots));
            }
        }

        return buffers;
    }

    // Matrix(l) at 4 sum_(i < l) (L 2^i + 1), L = S / 32; then RightSubtreeMatrix; then Fresh(1 .. Levels - 1)
    private int MatrixOffset(int level) => 4 * ((_levelWords * ((1 << level) - 1)) + level);

    private int RightOffset => MatrixOffset(Levels + 1);

    private int FreshOffset(int level) =>
        RightOffset + (4 * EntryWords(0)) + (4 * ((_levelWords * ((1 << level) - 2)) + (level - 1)));

    private int WindowOffset(int level) => 2 * _levelWords * ((1 << level) - 1);

    /// <summary>Clears the fault word (a stream-ordered memset; not inside a capture).</summary>
    public void ClearFault() => Fault.Clear();

    /// <summary>
    /// Issues every segment shape once, outside a capture, so that each kernel's module is loaded before a graph
    /// captures it, then clears the fault word. The contents of every buffer are unspecified afterwards.
    /// </summary>
    public void WarmUp()
    {
        for (var nu = 0; nu <= Levels; nu++)
        {
            IssueSegment(nu);
        }

        ClearFault();
    }

    /// <summary>
    /// Issues the segment of shape <paramref name="nu"/> on the workspace stream: the guard, the composes
    /// <c>N_1 .. N_nu</c> and, below <see cref="Levels"/>, the apply of <c>N_nu</c>. After
    /// <see cref="WarmUp"/> it allocates nothing, issues no memset and reads nothing back: capture-safe.
    /// </summary>
    public void IssueSegment(int nu)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nu);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(nu, Levels);
        IssueGuard(nu);
        for (var j = 1; j <= nu; j++)
        {
            var level = j - 1;
            var rightBase = j == 1 ? RightOffset : FreshOffset(j - 1);
            var outBase = j == nu ? MatrixOffset(j) : FreshOffset(j);
            if (_tiled[level] is { } tiled)
            {
                tiled.Compose(_matrices, rightBase, MatrixOffset(level), _matrices, outBase);
            }
            else if (_nodes[level] is { } node)
            {
                node.Compose(_matrices, rightBase, _matrices, outBase);
            }
        }

        if (nu == Levels)
        {
            return;
        }

        if (_tiled[nu] is { } tiledApply)
        {
            tiledApply.Apply(
                _matrices, MatrixOffset(nu), _windows, 0, 0, _resolved, _levelWords, _windows, WindowOffset(nu));
        }
        else if (_nodes[nu] is { } nodeApply)
        {
            var rows = new DivstepRowSource(
                _windows, _windows, 0, 0, 0, 0, DivstepOperandForm.TwosComplement, _windows, _resolved, _levelWords);
            nodeApply.Apply(_matrices, MatrixOffset(nu), rows, _windows, WindowOffset(nu));
        }
    }

    private void IssueGuard(int nu)
    {
        var context = new DivstepTreeKernels.AotContexts.DivstepGuard
        {
            Descriptor = Descriptor.ToProxy(),
            Matrices = _matrices.ToProxy(),
            Resolved = _resolved.ToProxy(),
            Fault = Fault.ToProxy(),
            Nu = nu,
            Levels = Levels,
            LevelWords = _levelWords,
            RightBase = RightOffset,
        };
        DivstepTreeKernels.LaunchDivstepGuardKernelPtr(context, gridDimX: 1, blockDimX: 32, hStream: _workspace.OperationStream);
    }

    /// <summary>Frees the buffers; the caller guarantees that no work is in flight.</summary>
    public void Dispose()
    {
        // A constructor that failed part way, or a tree without transform levels, leaves members unset: disposing a
        // default buffer does nothing, and the borrowed views own nothing
        foreach (var node in _nodes)
        {
            node?.Dispose();
        }

        _finishScratch?.Dispose();
        foreach (var buffer in _transposeTarget)
        {
            buffer.Dispose();
        }

        _partials.Dispose();
        _columns.Dispose();
        _matrices.Dispose();
        _windows.Dispose();
        Descriptor.Dispose();
        _resolved.Dispose();
        Fault.Dispose();

        // A borrowed view of _matrices: its Dispose frees nothing, but CURI0022 requires the call on every owned scope
        RightSubtreeMatrix.Dispose();
    }
}
