using Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// One tiled level of the divstep tree: the apply and the compose of entries of <c>n = W / 32</c> words plus a top word,
/// as 8 unsigned <c>n x n</c> products in tiled partial column sums, signed column sums with the top-word terms, and a
/// carry-select scan over the carries <c>{-1, 0, 1}</c>.
/// </summary>
/// <remarks>
/// The partial and column scratch belongs to the caller and may be shared by levels that never run at the same time:
/// <see cref="PartialWords"/> and <see cref="ColumnWords"/> give the sizes.
/// </remarks>
internal sealed class DivstepTiledLevel
{
    /// <summary>The products of one operation: 2 rows of 4 (apply), 4 entries of 2 (compose).</summary>
    public const int Products = 8;

    private readonly GpuWorkspace _workspace;
    private readonly GpuBigUInt _partials;
    private readonly GpuBigUInt _columns;
    private readonly int _threads;
    private readonly int _chunk;
    private readonly int _kTiles;
    private readonly int _chunks;

    /// <summary>Creates the level of <paramref name="words"/>-word entries (plus the top word).</summary>
    /// <param name="workspace">The workspace of every buffer.</param>
    /// <param name="words">The words <c>n = W / 32</c>.</param>
    /// <param name="partials">At least <see cref="PartialWords"/> words.</param>
    /// <param name="columns">At least <see cref="ColumnWords"/> words.</param>
    /// <param name="fault">The fault word.</param>
    public DivstepTiledLevel(GpuWorkspace workspace, int words, GpuBigUInt partials, GpuBigUInt columns, GpuBigUInt fault)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        if (partials.NumWords < PartialWords(words) || columns.NumWords < ColumnWords(words))
        {
            throw new ArgumentException($"The tiled scratch of n = {words} needs {PartialWords(words)} and {ColumnWords(words)} words.");
        }

        _workspace = workspace;
        N = words;
        _partials = partials;
        _columns = columns;
        Fault = fault;
        (_threads, _chunk) = LaunchSize(words);
        _kTiles = ((2 * words) - 1 + _threads - 1) / _threads;
        _chunks = (words + _chunk - 1) / _chunk;
    }

    /// <summary>Gets the words <c>n</c> of an entry below its top word.</summary>
    public int N { get; }

    /// <summary>Gets the fault word.</summary>
    public GpuBigUInt Fault { get; }

    /// <summary>
    /// The threads of a partial block (its columns) and the rows of <c>a</c> it sums: the measured production tiles at
    /// <c>n = 2048</c> and <c>4096</c>, smaller tiles below.
    /// </summary>
    public static (int Threads, int Chunk) LaunchSize(int words) => words switch
    {
        >= 4096 => (512, 256),
        >= 2048 => (256, 512),
        >= 128 => (128, 128),
        _ => (32, 32),
    };

    /// <summary>The words of partial column sums a level of <paramref name="words"/> words needs.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The count does not fit in an <see cref="int"/>.</exception>
    public static int PartialWords(int words)
    {
        var (_, chunk) = LaunchSize(words);
        var partials = Products * (((long)words + chunk - 1) / chunk) * ((2L * words) - 1) * 3;
        if (partials > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(words), words, "The partial column sums of a tiled level this wide exceed int.MaxValue words.");
        }

        return (int)partials;
    }

    /// <summary>The words of signed column sums a level of <paramref name="words"/> words needs (4 entries).</summary>
    public static int ColumnWords(int words) => 4 * ((2 * words) + 1) * 3;

    /// <summary>
    /// The words each thread of the carry kernel takes, for <paramref name="columns"/> columns per output: as few as fit
    /// 1024 threads, since each thread composes its words one after another.
    /// </summary>
    public static int CarryChunkWords(int columns) => (columns + 1023) / 1024;

    private DivstepTreeKernels.AotContexts.DivstepTiled Context(
        int kind, GpuBigUInt matrices, GpuBigUInt windows, GpuBigUInt resolved, GpuBigUInt output) => new()
    {
        Matrices = matrices.ToProxy(),
        Windows = windows.ToProxy(),
        Resolved = resolved.ToProxy(),
        Partials = _partials.ToProxy(),
        Columns = _columns.ToProxy(),
        Output = output.ToProxy(),
        Fault = Fault.ToProxy(),
        Kind = kind,
        N = N,
        EntryWords = N + 1,
        Chunk = _chunk,
        KTiles = _kTiles,
        Chunks = _chunks,
    };

    private void Launch(DivstepTreeKernels.AotContexts.DivstepTiled context)
    {
        var stream = _workspace.OperationStream;
        DivstepTreeKernels.LaunchDivstepTiledPartialKernelPtr(
            context, gridDimX: (uint)(Products * _kTiles * _chunks), blockDimX: (uint)_threads, hStream: stream);
        var threads = context.Outputs * context.ColumnCount;
        DivstepTreeKernels.LaunchDivstepTiledColumnKernelPtr(
            context, gridDimX: (uint)((threads + 255) / 256), blockDimX: 256, hStream: stream);
        var chunks = (context.ColumnCount + context.ChunkWords - 1) / context.ChunkWords;
        var carryThreads = (uint)Math.Min(1024, (chunks + 31) / 32 * 32);
        DivstepTreeKernels.LaunchDivstepTiledCarryKernelPtr(
            context, gridDimX: (uint)context.Outputs, blockDimX: carryThreads, hStream: stream);
    }

    /// <summary>
    /// The apply of the matrix at <paramref name="matrixBase"/> of <paramref name="matrices"/> to the window rows of
    /// <c>2n</c> words in <paramref name="windows"/>: rows <c>((M X) / 2^W) mod 2^W</c> into <paramref name="output"/> at
    /// <paramref name="outBase"/> (row g at <c>outBase + n</c>); a nonzero bit of <c>M X</c> below <c>W</c> sets the
    /// fault word.
    /// </summary>
    /// <param name="matrices">The matrix buffer.</param>
    /// <param name="matrixBase">The first word of the matrix: 4 entries of <c>n + 1</c> words.</param>
    /// <param name="windows">The window buffer.</param>
    /// <param name="fBase">The first word of f (when <paramref name="resolveLevelWords"/> is 0).</param>
    /// <param name="gBase">The first word of g (when <paramref name="resolveLevelWords"/> is 0).</param>
    /// <param name="resolved">The resolved window level (read when <paramref name="resolveLevelWords"/> is positive).</param>
    /// <param name="resolveLevelWords">The words <c>S / 32</c> of a level-0 window row of the tree, or 0.</param>
    /// <param name="output">The output buffer.</param>
    /// <param name="outBase">The first word of the output.</param>
    public void Apply(
        GpuBigUInt matrices, int matrixBase, GpuBigUInt windows, int fBase, int gBase, GpuBigUInt resolved,
        int resolveLevelWords, GpuBigUInt output, int outBase)
    {
        var context = Context(DivstepTreeKernels.TiledApply, matrices, windows, resolved, output);
        context.ABase = matrixBase;
        context.FBase = fBase;
        context.GBase = gBase;
        context.ResolveLevelWords = resolveLevelWords;
        context.ColumnCount = 2 * N;
        context.Outputs = 2;
        context.OutBase = outBase;
        context.OutStride = N;
        context.OutFirst = N;
        context.OutWords = N;
        context.CheckWords = N;
        context.ChunkWords = CarryChunkWords(2 * N);
        Launch(context);
    }

    /// <summary>
    /// The compose <c>R L</c> of the matrices at <paramref name="rightBase"/> and <paramref name="leftBase"/> of
    /// <paramref name="matrices"/>: four entries of <c>2n + 1</c> words into <paramref name="output"/> at
    /// <paramref name="outBase"/>.
    /// </summary>
    public void Compose(GpuBigUInt matrices, int rightBase, int leftBase, GpuBigUInt output, int outBase)
    {
        var context = Context(DivstepTreeKernels.TiledCompose, matrices, matrices, matrices, output);
        context.ABase = rightBase;
        context.BBase = leftBase;
        context.ColumnCount = (2 * N) + 1;
        context.Outputs = 4;
        context.OutBase = outBase;
        context.OutStride = (2 * N) + 1;
        context.OutFirst = 0;
        context.OutWords = (2 * N) + 1;
        context.CheckWords = 0;
        context.ChunkWords = CarryChunkWords((2 * N) + 1);
        Launch(context);
    }
}
