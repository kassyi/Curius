using Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// One transform-domain level of the divstep tree: the products of entries of <c>W</c> bits plus a sign, by the
/// three-prime 35-bit number-theoretic transform of length <c>m(W)</c> (<see cref="DivstepTreeShape.TransformLength"/>).
/// </summary>
/// <remarks>
/// <para>
/// The level owns an 8-stack per prime, 8 transforms of length <c>m</c>: slots 0-3 hold the left factor <c>L</c> of
/// the apply, which stays there until the compose <c>R L</c> of the same level, slots 4-7 the working operands.
/// </para>
/// <list type="bullet">
/// <item><description>Apply of <c>L</c> to the window <c>X(c - W, 2W)</c>: the rows <c>((L X) / 2^W) mod 2^W</c>, the
/// low <c>W</c> bits of <c>L X</c> checked to be zero.</description></item>
/// <item><description>Compose <c>R L</c>: the four entries of <c>2W/32 + 1</c> words.</description></item>
/// </list>
/// <para>Every value is two's complement; the sign enters at the unpack only.</para>
/// </remarks>
internal sealed class DivstepNodeLevel : IDisposable
{
    /// <summary>The slots of the stack.</summary>
    public const int Slots = 8;

    private const uint PrimeRows = 3;

    private readonly GpuWorkspace _workspace;
    private readonly GpuBigUInt[] _stack = new GpuBigUInt[3];
    private readonly GpuBigUInt[] _transposeTarget;
    private readonly DivstepFinishScratch _scratch;
    private readonly GpuBigUInt[][] _stackSlices;
    private readonly GpuBigUInt[][] _targetSlices;
    private readonly uint[] _inverseLength = new uint[3];

    /// <summary>
    /// Creates the level of entry width <paramref name="entryBits"/> with its 8-stack.
    /// </summary>
    /// <param name="workspace">The workspace of every buffer.</param>
    /// <param name="entryBits">The entry width <c>W</c>, a positive multiple of 32.</param>
    /// <param name="transposeTarget">Per prime at least <c>8 m</c> words, shared with the other levels.</param>
    /// <param name="scratch">The finish scratch, at least <see cref="FinishTiles"/> tiles, shared.</param>
    /// <param name="fault">The fault word: nonzero after a check fails; never cleared here.</param>
    /// <param name="transformLength">The transform length (default: the rule).</param>
    public DivstepNodeLevel(
        GpuWorkspace workspace, int entryBits, GpuBigUInt[] transposeTarget, DivstepFinishScratch scratch,
        GpuBigUInt fault, int transformLength = 0)
    {
        _workspace = workspace;
        EntryBits = entryBits;
        M = transformLength > 0 ? transformLength : DivstepTreeShape.TransformLength(entryBits);
        EntryWords = (entryBits / 32) + 1;
        WindowWords = 2 * entryBits / 32;
        LowWords = 35 * (entryBits / 1120);
        OutWords = entryBits / 32;
        ComposeWords = (2 * entryBits / 32) + 1;
        ApplyTiles = Tiles(WindowWords);
        ComposeTiles = Tiles(ComposeWords);
        if (M <= 512)
        {
            N1 = 1;
            N2 = M;
        }
        else
        {
            var shape = Ntt35ConvolutionLauncher.NttLaunchShape.For(M);
            N1 = shape.N1;
            N2 = shape.N2;
            if (N1 < 32 || Math.Max(ApplyTiles, ComposeTiles) * 32 > M)
            {
                throw new InvalidOperationException(
                    $"The tiled finish needs N1 >= 32 and at most m / 32 tiles: m = {M}, N1 = {N1}, tiles {ComposeTiles}.");
            }
        }

        Log2N2 = BitOperations.Log2((uint)N2);
        if (transposeTarget.Length != 3 || transposeTarget[0].NumWords < Slots * M)
        {
            throw new ArgumentException($"The transpose target needs 3 buffers of {Slots * M} words.", nameof(transposeTarget));
        }

        if (scratch.Tables.NumWords < FinishTiles)
        {
            throw new ArgumentException($"The finish scratch needs {FinishTiles} tiles.", nameof(scratch));
        }

        _transposeTarget = transposeTarget;
        _scratch = scratch;
        Fault = fault;
        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        for (var q = 0; q < 3; q++)
        {
            _inverseLength[q] = primes[q].InverseOfLength(M);
        }

        try
        {
            for (var q = 0; q < 3; q++)
            {
                _stack[q] = new GpuBigUInt(workspace, Slots * M);
            }
        }
        catch
        {
            DisposeStack();
            throw;
        }

        _stackSlices = new GpuBigUInt[Slots * Slots][];
        _targetSlices = new GpuBigUInt[Slots + 1][];
    }

    /// <summary>Gets the entry width <c>W</c>.</summary>
    public int EntryBits { get; }

    /// <summary>Gets the transform length <c>m</c>.</summary>
    public int M { get; }

    /// <summary>Gets the rows <c>N1</c> of the four-step split (1 on the single-row path).</summary>
    public int N1 { get; }

    /// <summary>Gets the columns <c>N2</c> of the four-step split (<c>m</c> on the single-row path).</summary>
    public int N2 { get; }

    /// <summary>Gets <c>log2(N2)</c>.</summary>
    public int Log2N2 { get; }

    /// <summary>Gets the words of an entry, <c>W / 32 + 1</c>.</summary>
    public int EntryWords { get; }

    /// <summary>Gets the words of a window row read by the apply, <c>2W / 32</c>.</summary>
    public int WindowWords { get; }

    /// <summary>Gets the words of the low field of a window row, <c>W' / 32</c>, <c>W' = 1120 floor(W / 1120)</c>.</summary>
    public int LowWords { get; }

    /// <summary>Gets the words of an apply row, <c>W / 32</c>.</summary>
    public int OutWords { get; }

    /// <summary>Gets the words of a compose entry, <c>2W / 32 + 1</c>.</summary>
    public int ComposeWords { get; }

    /// <summary>Gets the 35-word tiles of an apply row (counted from word 0).</summary>
    public int ApplyTiles { get; }

    /// <summary>Gets the 35-word tiles of a compose entry.</summary>
    public int ComposeTiles { get; }

    /// <summary>Gets the tiles of finish scratch the level needs (the larger of 2 rows and 4 entries).</summary>
    public int FinishTiles => FinishTilesFor(EntryBits);

    /// <summary>Gets the fault word.</summary>
    public GpuBigUInt Fault { get; }

    /// <summary>The 35-word tiles of <paramref name="words"/> words.</summary>
    public static int Tiles(int words) => (words + 34) / 35;

    /// <summary>The tiles of finish scratch a level of entry width <paramref name="entryBits"/> needs.</summary>
    public static int FinishTilesFor(int entryBits) =>
        Math.Max(2 * Tiles(2 * entryBits / 32), 4 * Tiles((2 * entryBits / 32) + 1));

    /// <summary>Gets slots <paramref name="first"/> .. <c>first + count - 1</c> of the stack of each prime.</summary>
    public GpuBigUInt[] StackSlice(int first, int count)
    {
        var key = (first * Slots) + count - 1;
        if (_stackSlices[key] is not { } slice)
        {
            slice = new GpuBigUInt[3];
            for (var q = 0; q < 3; q++)
            {
                slice[q] = _stack[q].BorrowWords(first * M, count * M);
            }

            _stackSlices[key] = slice;
        }

        return slice;
    }

    private GpuBigUInt[] TargetSlice(int count)
    {
        if (_targetSlices[count] is not { } slice)
        {
            slice = new GpuBigUInt[3];
            for (var q = 0; q < 3; q++)
            {
                slice[q] = _transposeTarget[q].BorrowWords(0, count * M);
            }

            _targetSlices[count] = slice;
        }

        return slice;
    }

    /// <summary>
    /// The rows of pass <paramref name="pass"/> (0 or 1) of a batched transform of <paramref name="count"/> slots: the
    /// range a row-range launch splits. The single-row path (<c>m &lt;= 512</c>) has one pass of one row per transform.
    /// </summary>
    public int PassRows(int count, bool inverse, int pass)
    {
        if (M <= 512)
        {
            return pass == 0 ? count : 0;
        }

        return count * (inverse == (pass == 0) ? N1 : N2);
    }

    /// <summary>
    /// The rows <c>[rowStart, rowEnd)</c> of pass <paramref name="pass"/> of the batched transform of slots
    /// <paramref name="first"/> .. <c>first + count - 1</c>. Pass 0 is followed by <see cref="Transpose"/>, then pass 1
    /// (four-step path). A pass may be split into any non-empty ranges, inside a transform included.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The slots run past <see cref="Slots"/>, the pass is not 0 or 1, or the
    /// rows are not a non-empty range of <see cref="PassRows"/>.</exception>
    public void RowPass(int first, int count, bool inverse, int pass, int rowStart, int rowEnd)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Slots - first);
        ArgumentOutOfRangeException.ThrowIfNegative(pass);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pass, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(rowStart);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rowStart, rowEnd);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rowEnd, PassRows(count, inverse, pass));
        var stack = StackSlice(first, count);
        if (M <= 512)
        {
            Ntt35ConvolutionLauncher.LaunchTablelessSharedRowRange(
                _workspace, stack, stack, M, rowStart, rowEnd, M, inverse, applyTwiddleAfter: false, rowsPerTransform: 0);
            return;
        }

        var firstRows = inverse ? N1 : N2;
        var firstL = inverse ? N2 : N1;
        var secondL = inverse ? N1 : N2;
        if (pass == 0)
        {
            Ntt35ConvolutionLauncher.LaunchTablelessSharedRowRange(
                _workspace, stack, stack, M, rowStart, rowEnd, firstL, inverse, applyTwiddleAfter: true, firstRows);
        }
        else
        {
            Ntt35ConvolutionLauncher.LaunchTablelessSharedRowRange(
                _workspace, TargetSlice(count), stack, M, rowStart, rowEnd, secondL, inverse, applyTwiddleAfter: false,
                rowsPerTransform: 0);
        }
    }

    /// <summary>The per-transform transposes between the passes (four-step path; nothing on the single-row path).</summary>
    public void Transpose(int first, int count, bool inverse)
    {
        if (M <= 512)
        {
            return;
        }

        var firstRows = inverse ? N1 : N2;
        var firstL = inverse ? N2 : N1;
        Ntt35ConvolutionLauncher.LaunchTransposeBatches(
            _workspace, StackSlice(first, count), TargetSlice(count), width: firstL, height: firstRows, matrixCount: count);
    }

    /// <summary>The forward or inverse transform of <paramref name="count"/> slots from <paramref name="first"/> as one batch.</summary>
    public void Transform(int first, int count, bool inverse)
    {
        RowPass(first, count, inverse, 0, 0, PassRows(count, inverse, 0));
        if (M > 512)
        {
            Transpose(first, count, inverse);
            RowPass(first, count, inverse, 1, 0, PassRows(count, inverse, 1));
        }
    }

    private DivstepTreeKernels.AotContexts.DivstepUnpack UnpackContext(int kind, int slotFirst) => new()
    {
        Stack1 = _stack[0].ToProxy(),
        Stack2 = _stack[1].ToProxy(),
        Stack3 = _stack[2].ToProxy(),
        Fault = Fault.ToProxy(),
        Kind = kind,
        SlotFirst = slotFirst,
        M = M,
        N1 = N1,
        N2 = N2,
        Log2N2 = Log2N2,
        EntryWords = EntryWords,
    };

    private static void SetRows(
        ref DivstepTreeKernels.AotContexts.DivstepUnpack context, in DivstepRowSource rows, int rowStart, int lowWords,
        int highWords)
    {
        context.RowsF = rows.F.ToProxy();
        context.RowsG = rows.G.ToProxy();
        context.Signs = rows.Signs.ToProxy();
        context.Resolved = rows.Resolved.ToProxy();
        context.FBase = rows.FBase;
        context.GBase = rows.GBase;
        context.FWords = rows.FWords;
        context.GWords = rows.GWords;
        context.ResolveLevelWords = rows.ResolveLevelWords;
        context.Form = (int)rows.Form;
        context.RowStart = rowStart;
        context.LowWords = lowWords;
        context.HighWords = highWords;
    }

    private void LaunchUnpack(DivstepTreeKernels.AotContexts.DivstepUnpack context, int slots)
    {
        if (M <= 512)
        {
            DivstepTreeKernels.LaunchDivstepUnpackRowKernelPtr(
                context, gridDimX: (uint)((M + 255) / 256), gridDimY: (uint)slots, blockDimX: 256,
                hStream: _workspace.OperationStream);
            return;
        }

        var tiles = (uint)((N1 >> 5) * (N2 >> 5));
        var blocks = Math.Min(Ntt35ConvolutionLauncher.PersistentBlocksFor(_workspace, 8), tiles);
        DivstepTreeKernels.LaunchDivstepUnpackKernelPtr(
            context, gridDimX: blocks, gridDimY: (uint)slots, blockDimX: 1024, hStream: _workspace.OperationStream);
    }

    /// <summary>Unpacks the four entries at <paramref name="entryBase"/> of <paramref name="matrices"/> into slots
    /// <paramref name="slotFirst"/> .. +3, checking each top word.</summary>
    public void UnpackEntries(GpuBigUInt matrices, int entryBase, int slotFirst)
    {
        var context = UnpackContext(DivstepTreeKernels.UnpackEntries, slotFirst);
        context.Entries = matrices.ToProxy();
        context.RowsF = matrices.ToProxy();
        context.RowsG = matrices.ToProxy();
        context.Signs = matrices.ToProxy();
        context.Resolved = matrices.ToProxy();
        context.EntryBase = entryBase;
        LaunchUnpack(context, 4);
    }

    /// <summary>
    /// Unpacks the fields of <c>f</c> and <c>g</c> into slots <paramref name="slotFirst"/> .. +3 (f low, f high, g low,
    /// g high): the low field <c>[rowStart, rowStart + lowWords)</c>, the high field the next
    /// <paramref name="highWords"/> words.
    /// </summary>
    public void UnpackRows(in DivstepRowSource rows, int rowStart, int lowWords, int highWords, int slotFirst)
    {
        var context = UnpackContext(DivstepTreeKernels.UnpackRows, slotFirst);
        context.Entries = rows.F.ToProxy();
        SetRows(ref context, rows, rowStart, lowWords, highWords);
        LaunchUnpack(context, 4);
    }

    /// <summary>The pointwise product <c>O = A B</c> of the 2 x 2 matrices at the three slot ranges.</summary>
    public void Pointwise(int aSlot, int bSlot, int oSlot)
    {
        var context = new DivstepTreeKernels.AotContexts.DivstepPointwise
        {
            Stack1 = _stack[0].ToProxy(),
            Stack2 = _stack[1].ToProxy(),
            Stack3 = _stack[2].ToProxy(),
            M = M,
            ASlot = aSlot,
            BSlot = bSlot,
            OSlot = oSlot,
        };
        var blocks = (uint)Math.Min(4096, (M + 255) / 256);
        DivstepTreeKernels.LaunchDivstepPointwiseKernelPtr(
            context, gridDimX: blocks, gridDimY: PrimeRows, blockDimX: 256, hStream: _workspace.OperationStream);
    }

    /// <summary>
    /// The three phases of the finish over <paramref name="outputs"/> outputs: the coefficients of output y are those of
    /// slot <c>loSlot + y loStride</c> plus, from limb <paramref name="shiftLimbs"/>, those of slot
    /// <c>hiSlot + y hiStride</c> (none for a negative <paramref name="hiSlot"/>); words
    /// <c>[outFirst, outFirst + outWords)</c> go to <paramref name="output"/> at <c>outBase + y outStride</c>, words
    /// below <paramref name="checkWords"/> must be zero.
    /// </summary>
    public void Finish(
        int outputs, int loSlot, int loStride, int hiSlot, int hiStride, int shiftLimbs, int tiles,
        GpuBigUInt output, int outBase, int outFirst, int outWords, int outStride, int checkWords)
    {
        var context = new DivstepTreeKernels.AotContexts.DivstepFinish
        {
            Residues1 = _stack[0].ToProxy(),
            Residues2 = _stack[1].ToProxy(),
            Residues3 = _stack[2].ToProxy(),
            Digits = _scratch.Digits.ToProxy(),
            Tables = _scratch.Tables.ToProxy(),
            CarryIns = _scratch.CarryIns.ToProxy(),
            Output = output.ToProxy(),
            Fault = Fault.ToProxy(),
            M = M,
            N1 = N1,
            N2 = N2,
            Log2N2 = Log2N2,
            Tiles = tiles,
            LoSlot = loSlot,
            LoStride = loStride,
            HiSlot = hiSlot,
            HiStride = hiStride,
            ShiftLimbs = shiftLimbs,
            OutBase = outBase,
            OutFirst = outFirst,
            OutWords = outWords,
            OutStride = outStride,
            CheckWords = checkWords,
            InvM1 = _inverseLength[0],
            InvM2 = _inverseLength[1],
            InvM3 = _inverseLength[2],
        };
        var stream = _workspace.OperationStream;
        if (M <= 512)
        {
            DivstepTreeKernels.LaunchDivstepFinishDigitsRowKernelPtr(
                context, gridDimX: (uint)((tiles + 7) / 8), gridDimY: (uint)outputs, blockDimX: 256, hStream: stream);
        }
        else
        {
            var totalBlocks = (uint)((N1 >> 5) * (N2 >> 5));
            DivstepTreeKernels.LaunchDivstepFinishDigitsKernelPtr(
                context, gridDimX: Math.Min(Ntt35ConvolutionLauncher.PersistentBlocksFor(_workspace, 2), totalBlocks),
                gridDimY: (uint)outputs, blockDimX: 1024, hStream: stream);
        }

        DivstepTreeKernels.LaunchDivstepFinishCarriesKernelPtr(
            context, gridDimX: (uint)outputs, blockDimX: 1024, hStream: stream);
        var wordBlocks = Math.Min(Ntt35ConvolutionLauncher.PersistentBlocksFor(_workspace, 8), (uint)((tiles + 7) / 8));
        DivstepTreeKernels.LaunchDivstepFinishWordsKernelPtr(
            context, gridDimX: wordBlocks, gridDimY: (uint)outputs, blockDimX: 256, hStream: stream);
    }

    /// <summary>
    /// The apply of the matrix at <paramref name="entryBase"/> of <paramref name="matrices"/> (its transforms stay in
    /// slots 0-3 for the compose) to the window rows: <c>((L X) / 2^W) mod 2^W</c> into <paramref name="output"/> at
    /// <paramref name="outBase"/>, row g at <c>outBase + W / 32</c>.
    /// </summary>
    public void Apply(GpuBigUInt matrices, int entryBase, in DivstepRowSource rows, GpuBigUInt output, int outBase)
    {
        var context = UnpackContext(DivstepTreeKernels.UnpackApply, 0);
        context.Entries = matrices.ToProxy();
        context.EntryBase = entryBase;
        SetRows(ref context, rows, 0, LowWords, WindowWords - LowWords);
        LaunchUnpack(context, Slots);
        Transform(0, Slots, inverse: false);
        Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);
        Transform(4, 4, inverse: true);
        FinishApply(output, outBase);
    }

    /// <summary>The finish of an apply whose products are in slots 4-7.</summary>
    public void FinishApply(GpuBigUInt output, int outBase) =>
        Finish(
            outputs: 2, loSlot: 4, loStride: 2, hiSlot: 5, hiStride: 2, shiftLimbs: LowWords * 32 / 35, tiles: ApplyTiles,
            output, outBase, outFirst: OutWords, outWords: OutWords, outStride: OutWords, checkWords: OutWords);

    /// <summary>Unpacks and transforms the left factor into slots 0-3 alone, as an apply does.</summary>
    public void LoadLeft(GpuBigUInt matrices, int entryBase)
    {
        UnpackEntries(matrices, entryBase, 0);
        Transform(0, 4, inverse: false);
    }

    /// <summary>
    /// The compose <c>R L</c> of the right factor at <paramref name="rightBase"/> of <paramref name="matrices"/> and the
    /// left factor kept in slots 0-3: four entries of <see cref="ComposeWords"/> words into <paramref name="output"/> at
    /// <paramref name="outBase"/>.
    /// </summary>
    /// <remarks>
    /// Slots 0-3 must hold the transforms of the left factor that the last <see cref="Apply"/> (or
    /// <see cref="LoadLeft"/>) of this level left there. Work that stops between the two leaves slots 0-3 undefined: run
    /// the segment again from its start.
    /// </remarks>
    public void Compose(GpuBigUInt matrices, int rightBase, GpuBigUInt output, int outBase)
    {
        UnpackEntries(matrices, rightBase, 4);
        Transform(4, 4, inverse: false);
        Pointwise(aSlot: 4, bSlot: 0, oSlot: 4);
        Transform(4, 4, inverse: true);
        Finish(
            outputs: 4, loSlot: 4, loStride: 1, hiSlot: -1, hiStride: 0, shiftLimbs: 0, tiles: ComposeTiles,
            output, outBase, outFirst: 0, outWords: ComposeWords, outStride: ComposeWords, checkWords: 0);
    }

    private void DisposeStack()
    {
        foreach (var buffer in _stack)
        {
            buffer.Dispose();
        }
    }

    public void Dispose() => DisposeStack();
}
