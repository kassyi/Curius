#nullable enable

using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

// Throwaway probe for #2846 (lane L2, step 1), not committed: the signed, correct, batched transform-domain node of
// design-l2.md sections 3 and 4 as a host class over HalfGcdSignedNodeProbeKernels. One node level of entry width W: the
// 8-stack (slots 0-3 the left factor L, slots 4-7 the working operands), the apply of N and the compose R L, both with
// two's complement operands and results.
internal sealed class HalfGcdSignedNode : IDisposable
{
    /// <summary>Mutants of the probe: the device ones go to the kernels, the host ones change a launch.</summary>
    internal const int GlobalRowTwiddle = 100;

    internal const int SingleTranspose = 101;
    internal const int ComposeSwapped = 102;

    /// <summary>The twiddle step of the row pass never takes the correction for crossing into the next transform.</summary>
    internal const int TwiddleStepWithoutBoundaryCorrection = 103;

    /// <summary>The twiddle state of a row range starts from the block index, as if the range started at row 0.</summary>
    internal const int TwiddleStartIgnoresRowStart = 104;

    /// <summary>The least transform length of the unpack and the finish: both tile the stack in 32 x 32 tiles.</summary>
    internal const int MinimumNodeLength = 1024;

    private readonly GpuWorkspace _workspace;
    private readonly int _batch;
    private readonly GpuBigUInt[] _stack = new GpuBigUInt[3];
    private readonly GpuBigUInt[] _tmp;
    private readonly bool _ownsTmp;
    private readonly Dictionary<(int First, int Count), (GpuBigUInt[] Stack, GpuBigUInt[] Tmp)> _slices = [];
    private readonly GpuBigUInt _digits;
    private readonly GpuBigUInt _tables;
    private readonly GpuBigUInt _carryIns;

    public HalfGcdSignedNode(
        GpuWorkspace workspace, int entryBits, int batch, GpuBigUInt[]? sharedTmp = null, int? transformLength = null)
    {
        _workspace = workspace;
        _batch = batch;
        EntryBits = entryBits;
        EntryWords = (entryBits / 32) + 1;
        WindowWords = 2 * entryBits / 32;
        HalfWords = 35 * (entryBits / 1120);
        OutWords = entryBits / 32;
        ComposeWords = (2 * entryBits / 32) + 1;
        M = transformLength ?? TransformLength(entryBits);
        var shape = Ntt35ConvolutionLauncher.NttLaunchShape.For(M);
        N1 = shape.N1;
        N2 = shape.N2;
        ApplyTiles = (WindowWords + 34) / 35;
        ComposeTiles = (ComposeWords + 34) / 35;
        for (var q = 0; q < 3; q++)
        {
            _stack[q] = new GpuBigUInt(workspace, 8 * M);
        }

        if (sharedTmp is null)
        {
            _tmp = new GpuBigUInt[3];
            for (var q = 0; q < 3; q++)
            {
                _tmp[q] = new GpuBigUInt(workspace, 8 * M);
            }

            _ownsTmp = true;
        }
        else
        {
            _tmp = sharedTmp;
        }

        Left = new GpuBigUInt(workspace, 4 * EntryWords);
        Right = new GpuBigUInt(workspace, 4 * EntryWords);
        Window = new GpuBigUInt(workspace, 2 * WindowWords);
        ApplyOut = new GpuBigUInt(workspace, 2 * OutWords);
        ComposeOut = new GpuBigUInt(workspace, 4 * ComposeWords);
        Fault = new GpuBigUInt(workspace, 1);
        _digits = new GpuBigUInt(workspace, 4 * ComposeTiles * 64);
        _tables = new GpuBigUInt(workspace, 4 * ComposeTiles);
        _carryIns = new GpuBigUInt(workspace, 4 * ComposeTiles);
        Fault.Clear();
    }

    /// <summary>Gets the entry width W in bits.</summary>
    public int EntryBits { get; }

    /// <summary>Gets the words of an entry, <c>W / 32 + 1</c>.</summary>
    public int EntryWords { get; }

    /// <summary>Gets the words of one window half-row f or g, <c>2 W / 32</c>.</summary>
    public int WindowWords { get; }

    /// <summary>Gets the words of the low part of a window, <c>W' / 32</c> with <c>W' = 1120 floor(W / 1120)</c>.</summary>
    public int HalfWords { get; }

    /// <summary>Gets the words of an apply result row, <c>W / 32</c>.</summary>
    public int OutWords { get; }

    /// <summary>Gets the words of a compose result entry, <c>2 W / 32 + 1</c>.</summary>
    public int ComposeWords { get; }

    public int M { get; }

    public int N1 { get; }

    public int N2 { get; }

    public int ApplyTiles { get; }

    public int ComposeTiles { get; }

    /// <summary>
    /// Gets or sets the mutant: 0 none, 1 to 7 the device mutants of the probe kernels, 100 to 102 the host ones of this
    /// node, 103 and 104 those of the product row pass (passed to it as its probe mutant).
    /// </summary>
    public int Mutant { get; set; }

    /// <summary>Gets the left factor: 4 entries (row-major) of <see cref="EntryWords"/> words.</summary>
    public GpuBigUInt Left { get; }

    /// <summary>Gets the right factor of a compose: 4 entries of <see cref="EntryWords"/> words.</summary>
    public GpuBigUInt Right { get; }

    /// <summary>Gets the window X: f then g, <see cref="WindowWords"/> words each.</summary>
    public GpuBigUInt Window { get; }

    /// <summary>Gets the two rows of an apply, <see cref="OutWords"/> words each.</summary>
    public GpuBigUInt ApplyOut { get; }

    /// <summary>Gets the four entries of a compose, <see cref="ComposeWords"/> words each.</summary>
    public GpuBigUInt ComposeOut { get; }

    /// <summary>Gets the fault word: nonzero when an apply found a nonzero bit below W.</summary>
    public GpuBigUInt Fault { get; }

    /// <summary>
    /// The transform length of a node level (design section 2.1): the least power of two that holds the longer of the
    /// linear convolutions of the apply and of the compose.
    /// </summary>
    public static int TransformLength(int entryBits)
    {
        var le = (entryBits + 32 + 34) / 35;
        var wp = 1120 * (entryBits / 1120);
        var lhi = ((2 * entryBits) - wp + 34) / 35;
        var needed = le + Math.Max(le, lhi) - 1;
        var m = 2;
        while (m < needed)
        {
            m *= 2;
        }

        return m;
    }

    public GpuBigUInt[] StackSlice(int first, int count) => Slices(first, count).Stack;

    public GpuBigUInt[] TmpSlice(int first, int count) => Slices(first, count).Tmp;

    private (GpuBigUInt[] Stack, GpuBigUInt[] Tmp) Slices(int first, int count)
    {
        if (!_slices.TryGetValue((first, count), out var slices))
        {
            var stack = new GpuBigUInt[3];
            var tmp = new GpuBigUInt[3];
            for (var q = 0; q < 3; q++)
            {
                stack[q] = _stack[q].BorrowWords(first * M, count * M);
                tmp[q] = _tmp[q].BorrowWords(first * M, count * M);
            }

            slices = (stack, tmp);
            _slices[(first, count)] = slices;
        }

        return slices;
    }

    private static IEnumerable<(int Start, int End)> RowRanges(int rows, int parts)
    {
        // uneven parts: the first rows % parts ranges take one row more
        var size = rows / parts;
        var extra = rows % parts;
        var start = 0;
        for (var i = 0; i < parts; i++)
        {
            var end = start + size + (i < extra ? 1 : 0);
            if (end > start)
            {
                yield return (start, end);
            }

            start = end;
        }
    }

    /// <summary>
    /// The forward or inverse transform of <paramref name="count"/> slots from <paramref name="first"/>, as one batch:
    /// per prime one row pass over all their rows, one transpose of each, one row pass. <paramref name="parts"/> splits
    /// each row pass into that many launches over row ranges.
    /// </summary>
    public void Transform(int first, int count, bool inverse, int parts = 1)
    {
        var (stack, tmp) = Slices(first, count);
        if (M <= 512)
        {
            foreach (var (start, end) in RowRanges(count, parts))
            {
                Ntt35ConvolutionLauncher.LaunchTablelessSharedRowRange(
                    _workspace, stack, stack, M, start, end, M, inverse, applyTwiddleAfter: false, rowsPerTransform: 0,
                    RowPassMutant);
            }

            return;
        }

        var firstRows = inverse ? N1 : N2;
        var firstL = inverse ? N2 : N1;
        var secondRows = inverse ? N2 : N1;
        var secondL = inverse ? N1 : N2;
        var rowsPer = Mutant == GlobalRowTwiddle ? 0 : firstRows;
        foreach (var (start, end) in RowRanges(count * firstRows, parts))
        {
            Ntt35ConvolutionLauncher.LaunchTablelessSharedRowRange(
                _workspace, stack, stack, M, start, end, firstL, inverse, applyTwiddleAfter: true, rowsPer, RowPassMutant);
        }

        if (Mutant == SingleTranspose)
        {
            Ntt35ConvolutionLauncher.LaunchTransposeBatches(
                _workspace, stack, tmp, width: firstL, height: count * firstRows, matrixCount: 1);
        }
        else
        {
            Ntt35ConvolutionLauncher.LaunchTransposeBatches(
                _workspace, stack, tmp, width: firstL, height: firstRows, matrixCount: count);
        }

        foreach (var (start, end) in RowRanges(count * secondRows, parts))
        {
            Ntt35ConvolutionLauncher.LaunchTablelessSharedRowRange(
                _workspace, tmp, stack, M, start, end, secondL, inverse, applyTwiddleAfter: false, rowsPerTransform: 0,
                RowPassMutant);
        }
    }

    // Transforms of the slots in groups of the batch size (a batch of 1 is one transform at a time)
    private void TransformGroups(int first, int count, bool inverse)
    {
        var step = Math.Min(_batch, count);
        for (var s = first; s < first + count; s += step)
        {
            Transform(s, step, inverse);
        }
    }

    // The product kernel's probe mutant (Ntt35TablelessKernels.ProbeMutant*) of the host mutant of this node
    private int RowPassMutant => Mutant switch
    {
        TwiddleStepWithoutBoundaryCorrection => Ntt35TablelessKernels.ProbeMutantNoBoundaryCorrection,
        TwiddleStartIgnoresRowStart => Ntt35TablelessKernels.ProbeMutantRowStartIgnored,
        _ => 0,
    };

    // Below MinimumNodeLength the 32 x 32 tiling of the unpack and the finish has no tile (N1 < 32): the kernels would
    // launch no block and write nothing, so the node refuses the length (the transforms alone still run there)
    private void EnsureTiledLength()
    {
        if (M < MinimumNodeLength)
        {
            throw new NotSupportedException(
                $"The probe node unpacks and finishes in 32 x 32 tiles and needs m >= {MinimumNodeLength}; m = {M} (W = {EntryBits}) would write nothing.");
        }
    }

    public void Unpack(int kind, int slotFirst, int slotCount, GpuBigUInt sourceA, GpuBigUInt sourceX)
    {
        EnsureTiledLength();
        var context = new HalfGcdSignedNodeProbeKernels.AotContexts.SignedUnpack
        {
            SourceA = sourceA.ToProxy(),
            SourceX = sourceX.ToProxy(),
            Stack1 = _stack[0].ToProxy(),
            Stack2 = _stack[1].ToProxy(),
            Stack3 = _stack[2].ToProxy(),
            Kind = kind,
            SlotFirst = slotFirst,
            M = M,
            N1 = N1,
            N2 = N2,
            EntryWords = EntryWords,
            HalfWords = HalfWords,
            WindowWords = WindowWords,
            Mutant = Mutant < 100 ? Mutant : 0,
        };
        var tiles = (uint)((N1 >> 5) * (N2 >> 5));
        var blocks = Math.Min(Ntt35ConvolutionLauncher.PersistentBlocksFor(_workspace, 8), tiles);
        HalfGcdSignedNodeProbeKernels.LaunchSignedUnpackKernelPtr(
            context, gridDimX: blocks, gridDimY: (uint)slotCount, blockDimX: 1024, hStream: _workspace.Stream);
    }

    public void Pointwise(int aSlot, int bSlot, int oSlot)
    {
        var context = new HalfGcdSignedNodeProbeKernels.AotContexts.SignedPointwise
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
        HalfGcdSignedNodeProbeKernels.LaunchSignedPointwiseKernelPtr(
            context, gridDimX: blocks, gridDimY: 3, blockDimX: 256, hStream: _workspace.Stream);
    }

    /// <summary>
    /// The three phases of the finish over <paramref name="outputs"/> outputs: the digits of output y are the residues
    /// of slot <c>loSlot + y loStride</c> plus, from limb <paramref name="shiftLimbs"/>, those of slot
    /// <c>hiSlot + y hiStride</c> (none for a negative <paramref name="hiSlot"/>); words
    /// <c>[outFirst, outFirst + outWords)</c> go to <paramref name="output"/> at <c>y outStride</c>, words below
    /// <paramref name="checkWords"/> must be zero.
    /// </summary>
    public void RunFinish(
        int outputs, int loSlot, int loStride, int hiSlot, int hiStride, int shiftLimbs, int tiles,
        GpuBigUInt output, int outFirst, int outWords, int outStride, int checkWords)
    {
        EnsureTiledLength();
        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        var context = new HalfGcdSignedNodeProbeKernels.AotContexts.SignedFinish
        {
            Residues1 = _stack[0].ToProxy(),
            Residues2 = _stack[1].ToProxy(),
            Residues3 = _stack[2].ToProxy(),
            Digits = _digits.ToProxy(),
            Tables = _tables.ToProxy(),
            CarryIns = _carryIns.ToProxy(),
            Output = output.ToProxy(),
            Fault = Fault.ToProxy(),
            M = M,
            N1 = N1,
            N2 = N2,
            Tiles = tiles,
            LoSlot = loSlot,
            LoStride = loStride,
            HiSlot = hiSlot,
            HiStride = hiStride,
            ShiftLimbs = shiftLimbs,
            OutFirst = outFirst,
            OutWords = outWords,
            OutStride = outStride,
            CheckWords = checkWords,
            Mutant = Mutant < 100 ? Mutant : 0,
            InvM1 = primes[0].InverseOfLength(M),
            InvM2 = primes[1].InverseOfLength(M),
            InvM3 = primes[2].InverseOfLength(M),
        };
        var stream = _workspace.Stream;
        var totalBlocks = (uint)((N1 >> 5) * (N2 >> 5));
        HalfGcdSignedNodeProbeKernels.LaunchSignedFinishDigitsKernelPtr(
            context, gridDimX: Math.Min(Ntt35ConvolutionLauncher.PersistentBlocksFor(_workspace, 2), totalBlocks),
            gridDimY: (uint)outputs, blockDimX: 1024, hStream: stream);
        HalfGcdSignedNodeProbeKernels.LaunchSignedFinishCarriesKernelPtr(
            context, gridDimX: (uint)outputs, blockDimX: 1024, hStream: stream);
        var wordBlocks = Math.Min(Ntt35ConvolutionLauncher.PersistentBlocksFor(_workspace, 8), (uint)((tiles + 7) / 8));
        HalfGcdSignedNodeProbeKernels.LaunchSignedFinishWordsKernelPtr(
            context, gridDimX: wordBlocks, gridDimY: (uint)outputs, blockDimX: 256, hStream: stream);
    }

    /// <summary>Apply of the left factor to the window: rows <c>((N X) / 2^W) mod 2^W</c> into <see cref="ApplyOut"/>.</summary>
    public void Apply()
    {
        Unpack(kind: 0, slotFirst: 0, slotCount: 8, Left, Window);
        TransformGroups(0, 8, inverse: false);
        Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);
        TransformGroups(4, 4, inverse: true);
        RunFinish(
            outputs: 2, loSlot: 4, loStride: 2, hiSlot: 5, hiStride: 2, shiftLimbs: HalfWords * 32 / 35,
            tiles: ApplyTiles, ApplyOut, outFirst: OutWords, outWords: OutWords, outStride: OutWords,
            checkWords: OutWords);
    }

    /// <summary>Compose <c>R L</c> into <see cref="ComposeOut"/>, with the transforms of L kept in slots 0-3.</summary>
    public void Compose()
    {
        Unpack(kind: 1, slotFirst: 4, slotCount: 4, Right, Right);
        TransformGroups(4, 4, inverse: false);
        if (Mutant == ComposeSwapped)
        {
            Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);
        }
        else
        {
            Pointwise(aSlot: 4, bSlot: 0, oSlot: 4);
        }

        TransformGroups(4, 4, inverse: true);
        RunFinish(
            outputs: 4, loSlot: 4, loStride: 1, hiSlot: -1, hiStride: 0, shiftLimbs: 0, tiles: ComposeTiles,
            ComposeOut, outFirst: 0, outWords: ComposeWords, outStride: ComposeWords, checkWords: 0);
    }

    /// <summary>Writes the residues of the coefficients as the finish expects them after an inverse transform.</summary>
    public void SetCoefficients(int slot, IReadOnlyList<BigInteger> coefficients)
    {
        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        for (var q = 0; q < 3; q++)
        {
            var host = new uint[M];
            var p = new BigInteger(primes[q].Prime);
            for (var j = 0; j < coefficients.Count; j++)
            {
                // The finish multiplies by the inverse of M: store c M mod p
                var residue = (uint)(((coefficients[j] * M % p) + p) % p);
                var index = M <= 512 ? j : (int)(((long)(j % N2) * N1) + (j / N2));
                host[index] = residue;
            }

            using var upload = new GpuBigUInt(_workspace, host);
            _stack[q].BorrowWords(slot * M, M).CopyFrom(upload);
        }
    }

    public void Dispose()
    {
        foreach (var x in _stack)
        {
            x.Dispose();
        }

        if (_ownsTmp)
        {
            foreach (var x in _tmp)
            {
                x.Dispose();
            }
        }

        Left.Dispose();
        Right.Dispose();
        Window.Dispose();
        ApplyOut.Dispose();
        ComposeOut.Dispose();
        Fault.Dispose();
        _digits.Dispose();
        _tables.Dispose();
        _carryIns.Dispose();
    }
}
