using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

// Throwaway probe kernels (#2846 lane L2 step 1), not committed: the signed transform-domain node of design-l2.md
// sections 3, 4.4, 4.5 and 4.6. Two's complement operands, the sign enters at the unpack only; a 96-bit Garner lift with
// centering; floor carries over {-1, 0, 1, 2} in three phases (digits and tile tables, a scan of the tables, the words).
// The 8-stack of a level holds 8 transforms of length m of each prime back to back (slot s at word s * m).
[SkipSnapshotConsistency("Throwaway signed node probe")]
[ExcludeFromCodeCoverage]
public static partial class HalfGcdSignedNodeProbeKernels
{
    /// <summary>No mutant.</summary>
    public const int MutantNone = 0;

    /// <summary>The digit split truncates (<c>/ 64</c>) instead of flooring (<c>&gt;&gt; 6</c>).</summary>
    public const int MutantTruncatingSplit = 1;

    /// <summary>The carry table has no state 2.</summary>
    public const int MutantNoState2 = 2;

    /// <summary>The carry table has no state -1.</summary>
    public const int MutantNoStateMinus1 = 3;

    /// <summary>The lift centers above <c>H + 1</c> instead of above <c>H</c>.</summary>
    public const int MutantCenterHPlusOne = 4;

    /// <summary>The top limb of a signed operand is read unsigned.</summary>
    public const int MutantUnsignedTopLimb = 5;

    /// <summary>Phase 3 skips a negative carry-in: a tile carry of -1 is taken as 0.</summary>
    public const int MutantNegativeCarryInSkipped = 6;

    /// <summary>The low-bit check is skipped: a nonzero word below <c>CheckWords</c> never sets the fault word.</summary>
    public const int MutantLowBitCheckSkipped = 7;

    /// <summary>The low-bit check reads a digit before the carry into it is added; the output words keep the carry.</summary>
    public const int MutantLowBitCheckWithoutCarryIn = 8;

    private const ulong Mask35 = 0x7FFFFFFFFUL;

    // P = P1 P2 P3 and H = (P - 1) / 2 as 32-bit words (python -I, bounds oracle)
    private const uint PLo = 436207617u;
    private const uint PMid = 1761345538u;
    private const uint PHigh = 1306368001u;
    private const uint HLo = 218103808u;
    private const uint HMid = 3028156417u;
    private const uint HHigh = 653184000u;

    /// <summary>The identity table of the carries: carry c (stored as c + 1) goes to carry c.</summary>
    private const uint IdentityTable = 0xE4u;

    /// <summary>Operands of the unpack, one launch per operation, the slot in <c>BlockIndex.Y</c>.</summary>
    public struct SignedUnpackContext
    {
        [GpuReadOnly]
        public uint[] SourceA;

        [GpuReadOnly]
        public uint[] SourceX;

        public uint[] Stack1;
        public uint[] Stack2;
        public uint[] Stack3;
        public int Kind;
        public int SlotFirst;
        public int M;
        public int N1;
        public int N2;
        public int EntryWords;
        public int HalfWords;
        public int WindowWords;
        public int Mutant;
    }

    /// <summary>The pointwise product of two 2 x 2 matrices held as slots of the stack.</summary>
    public struct SignedPointwiseContext
    {
        public uint[] Stack1;
        public uint[] Stack2;
        public uint[] Stack3;
        public int M;
        public int ASlot;
        public int BSlot;
        public int OSlot;
    }

    /// <summary>The three phases of the finish.</summary>
    public struct SignedFinishContext
    {
        [GpuReadOnly]
        public uint[] Residues1;

        [GpuReadOnly]
        public uint[] Residues2;

        [GpuReadOnly]
        public uint[] Residues3;

        public uint[] Digits;
        public uint[] Tables;
        public uint[] CarryIns;
        public uint[] Output;
        public uint[] Fault;
        public int M;
        public int N1;
        public int N2;
        public int Tiles;
        public int LoSlot;
        public int LoStride;
        public int HiSlot;
        public int HiStride;
        public int ShiftLimbs;
        public int OutFirst;
        public int OutWords;
        public int OutStride;
        public int CheckWords;
        public int Mutant;
        public uint InvM1;
        public uint InvM2;
        public uint InvM3;
    }

    /// <summary>
    /// Limb <c>j</c> (35 bits) of <c>nw</c> words at <c>baseWord</c>: zero from limb <c>limbs</c> on; in the signed form
    /// the words above are copies of the sign and the top limb is sign-extended.
    /// </summary>
    [GpuDeviceFunction]
    private static long ExtractLimb(
        [GpuReadOnly] uint[] source, int baseWord, int nw, bool signedForm, int j, int limbs, int mutant)
    {
        if (j >= limbs)
        {
            return 0L;
        }

        ulong bitPos = (ulong)(uint)j * 35UL;
        int w = (int)(bitPos >> 5);
        int off = (int)(bitPos & 31UL);
        uint fill = 0u;
        if (signedForm && (source[baseWord + nw - 1] >> 31) != 0u)
        {
            fill = 0xFFFFFFFFu;
        }

        uint w0 = w < nw ? source[baseWord + w] : fill;
        uint w1 = w + 1 < nw ? source[baseWord + w + 1] : fill;
        uint w2 = w + 2 < nw ? source[baseWord + w + 2] : fill;
        ulong lo64 = w0 | ((ulong)w1 << 32);
        ulong field = lo64 & Mask35;
        if (off != 0)
        {
            field = ((lo64 >> off) | ((ulong)w2 << (64 - off))) & Mask35;
        }

        long value = (long)field;
        if (signedForm && j == limbs - 1 && mutant != MutantUnsignedTopLimb)
        {
            value = (long)(field << 29) >> 29;
        }

        return value;
    }

    [GpuDeviceFunction]
    private static uint ResidueOf(long value, uint prime, ulong magic)
    {
        if (value >= 0L)
        {
            return NttPrimeArithmetic.ModReduce64Barrett((ulong)value, prime, magic);
        }

        uint r = NttPrimeArithmetic.ModReduce64Barrett((ulong)(-value), prime, magic);
        return r == 0u ? 0u : prime - r;
    }

    [GpuDeviceFunction]
    private static void StoreResidues(SignedUnpackContext ctx, int index, long limb)
    {
        ctx.Stack1[index] = ResidueOf(limb, NttPrimeArithmetic.Prime1, NttPrimeArithmetic.BarrettMagic1);
        ctx.Stack2[index] = ResidueOf(limb, NttPrimeArithmetic.Prime2, NttPrimeArithmetic.BarrettMagic2);
        ctx.Stack3[index] = ResidueOf(limb, NttPrimeArithmetic.Prime3, NttPrimeArithmetic.BarrettMagic3);
    }

    [GpuDeviceFunction]
    private static long LimbOfSlot(SignedUnpackContext ctx, int slot, int j)
    {
        int baseWord;
        int nw;
        bool signedForm = true;
        bool useWindow = false;
        if (ctx.Kind == 0 && slot >= 4)
        {
            // the window X = (f, g), each of WindowWords words: f_lo, f_hi, g_lo, g_hi
            useWindow = true;
            int g = slot >= 6 ? ctx.WindowWords : 0;
            if ((slot & 1) == 0)
            {
                baseWord = g;
                nw = ctx.HalfWords;
                signedForm = false;
            }
            else
            {
                baseWord = g + ctx.HalfWords;
                nw = ctx.WindowWords - ctx.HalfWords;
            }
        }
        else
        {
            int entry = ctx.Kind == 0 ? slot : slot - 4;
            baseWord = entry * ctx.EntryWords;
            nw = ctx.EntryWords;
        }

        int limbs = (nw * 32 + 34) / 35;
        if (useWindow)
        {
            return ExtractLimb(ctx.SourceX, baseWord, nw, signedForm, j, limbs, ctx.Mutant);
        }

        return ExtractLimb(ctx.SourceA, baseWord, nw, signedForm, j, limbs, ctx.Mutant);
    }

    /// <summary>
    /// Unpacks one operand (slot <c>SlotFirst + BlockIndex.Y</c>) into 35-bit limbs mod the three primes, in the layout
    /// of the library's tiled unpack: limb <c>j = a N2 + b</c> at <c>b N1 + a</c>.
    /// </summary>
    [GpuKernel]
    public static void SignedUnpackKernel(SignedUnpackContext ctx)
    {
        int tid = ThreadIndex.X;
        int tx = tid & 31;
        int ty = tid >> 5;
        int slot = ctx.SlotFirst + BlockIndex.Y;
        int slotBase = slot * ctx.M;

        int tilesX = ctx.N2 >> 5;
        int tilesY = ctx.N1 >> 5;
        int totalTiles = tilesX * tilesY;
        int tilesXMask = tilesX - 1;
        int log2TilesX = 31 - (int)Gpu.CountLeadingZeros((uint)tilesX);
        int log2N2 = log2TilesX + 5;

        var sTileLo = new SharedMemory<uint>(1056);
        var sTileHi = new SharedMemory<uint>(1056);

        for (int tileIdx = BlockIndex.X; tileIdx < totalTiles; tileIdx += GridDimension.X)
        {
            int bx = tileIdx & tilesXMask;
            int by = tileIdx >> log2TilesX;
            int r0 = bx << 5;
            int c0 = by << 5;

            int jIn = ((c0 + ty) << log2N2) + (r0 + tx);
            long valIn = LimbOfSlot(ctx, slot, jIn);
            ulong bits = (ulong)valIn;
            int inSlot = ty * 33 + tx;
            sTileLo[inSlot] = (uint)bits;
            sTileHi[inSlot] = (uint)(bits >> 32);

            Gpu.SyncThreads();

            int dstIdx = (r0 + ty) * ctx.N1 + (c0 + tx);
            int outSlot = tx * 33 + ty;
            long val = (long)(sTileLo[outSlot] | ((ulong)sTileHi[outSlot] << 32));
            StoreResidues(ctx, slotBase + dstIdx, val);

            Gpu.SyncThreads();
        }
    }

    /// <summary>
    /// <c>O = A B</c> point by point for one prime (grid row <c>BlockIndex.Y</c>): <c>A</c>, <c>B</c> and <c>O</c> are
    /// the 2 x 2 matrices at slots <c>ASlot .. +3</c>, <c>BSlot .. +3</c>, <c>OSlot .. +3</c> (row-major), and <c>O</c> may be
    /// <c>A</c> or <c>B</c>: a point is read in full before it is written.
    /// </summary>
    [GpuKernel]
    public static void SignedPointwiseKernel(SignedPointwiseContext ctx)
    {
        uint[] stack = ctx.Stack1;
        uint prime = NttPrimeArithmetic.Prime1;
        ulong magic = NttPrimeArithmetic.BarrettMagic1;
        if (BlockIndex.Y == 1)
        {
            stack = ctx.Stack2;
            prime = NttPrimeArithmetic.Prime2;
            magic = NttPrimeArithmetic.BarrettMagic2;
        }
        else if (BlockIndex.Y == 2)
        {
            stack = ctx.Stack3;
            prime = NttPrimeArithmetic.Prime3;
            magic = NttPrimeArithmetic.BarrettMagic3;
        }

        int m = ctx.M;
        int a0 = ctx.ASlot * m;
        int b0 = ctx.BSlot * m;
        int o0 = ctx.OSlot * m;
        int stride = GridDimension.X * BlockDimension.X;
        for (int k = BlockIndex.X * BlockDimension.X + ThreadIndex.X; k < m; k += stride)
        {
            uint a00 = stack[a0 + k];
            uint a01 = stack[a0 + m + k];
            uint a10 = stack[a0 + 2 * m + k];
            uint a11 = stack[a0 + 3 * m + k];
            uint b00 = stack[b0 + k];
            uint b01 = stack[b0 + m + k];
            uint b10 = stack[b0 + 2 * m + k];
            uint b11 = stack[b0 + 3 * m + k];
            stack[o0 + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a00, b00, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a01, b10, prime, magic), prime);
            stack[o0 + m + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a00, b01, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a01, b11, prime, magic), prime);
            stack[o0 + 2 * m + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a10, b00, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a11, b10, prime, magic), prime);
            stack[o0 + 3 * m + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a10, b01, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a11, b11, prime, magic), prime);
        }
    }

    /// <summary>The 96-bit value x in [0, P) centered: x when x &lt;= H, else x - P modulo 2^96.</summary>
    [GpuDeviceFunction]
    private static void CenterLift(
        uint lo, uint mid, uint high, int mutant, out uint outLo, out uint outMid, out uint outHigh)
    {
        // x > H, or x > H + 1 for the mutant (H + 1 only differs in the low word: HLo + 1 does not carry)
        uint thresholdLo = mutant == MutantCenterHPlusOne ? HLo + 1u : HLo;
        bool above = high > HHigh
            || (high == HHigh && (mid > HMid || (mid == HMid && lo > thresholdLo)));
        outLo = lo;
        outMid = mid;
        outHigh = high;
        if (above)
        {
            ulong low64 = lo | ((ulong)mid << 32);
            ulong p64 = PLo | ((ulong)PMid << 32);
            ulong diff = low64 - p64;
            outLo = (uint)diff;
            outMid = (uint)(diff >> 32);
            outHigh = high - PHigh - (low64 < p64 ? 1u : 0u);
        }
    }

    [GpuDeviceFunction]
    private static void LoadCoefficient(
        SignedFinishContext ctx, int y, int j, int slot, int log2N2,
        SharedMemory<uint> sLo, SharedMemory<uint> sMid, SharedMemory<uint> sHi)
    {
        uint lo = 0u;
        uint mid = 0u;
        uint high = 0u;
        if (j >= 0 && j < ctx.M)
        {
            int idx = ((j & (ctx.N2 - 1)) * ctx.N1) + (j >> log2N2);
            int baseLo = (ctx.LoSlot + y * ctx.LoStride) * ctx.M;
            uint a1 = ctx.Residues1[baseLo + idx];
            uint a2 = ctx.Residues2[baseLo + idx];
            uint a3 = ctx.Residues3[baseLo + idx];
            if (ctx.HiSlot >= 0 && j >= ctx.ShiftLimbs)
            {
                // the linear recombination y = lo + 2^W' hi, added in the residues: the sum is the true coefficient,
                // inside the centered range (bound of design-l2 section 4.5)
                int j2 = j - ctx.ShiftLimbs;
                int idx2 = ((j2 & (ctx.N2 - 1)) * ctx.N1) + (j2 >> log2N2);
                int baseHi = (ctx.HiSlot + y * ctx.HiStride) * ctx.M;
                a1 = NttPrimeArithmetic.ModAdd(a1, ctx.Residues1[baseHi + idx2], NttPrimeArithmetic.Prime1);
                a2 = NttPrimeArithmetic.ModAdd(a2, ctx.Residues2[baseHi + idx2], NttPrimeArithmetic.Prime2);
                a3 = NttPrimeArithmetic.ModAdd(a3, ctx.Residues3[baseHi + idx2], NttPrimeArithmetic.Prime3);
            }

            uint v1 = NttPrimeArithmetic.ModMulBarrett(
                a1, ctx.InvM1, NttPrimeArithmetic.Prime1, NttPrimeArithmetic.BarrettMagic1);
            uint v2 = NttPrimeArithmetic.ModMulBarrett(
                a2, ctx.InvM2, NttPrimeArithmetic.Prime2, NttPrimeArithmetic.BarrettMagic2);
            uint v3 = NttPrimeArithmetic.ModMulBarrett(
                a3, ctx.InvM3, NttPrimeArithmetic.Prime3, NttPrimeArithmetic.BarrettMagic3);
            NttPrimeArithmetic.ReconstructCrt3(v1, v2, v3, out uint xLo, out uint xMid, out uint xHigh);
            CenterLift(xLo, xMid, xHigh, ctx.Mutant, out lo, out mid, out high);
        }

        sLo[slot] = lo;
        sMid[slot] = mid;
        sHi[slot] = high;
    }

    /// <summary>The table of one digit: for the carry in c = -1, 0, 1, 2 (stored as c + 1) the carry out, floor((d + c) / 2^35).</summary>
    [GpuDeviceFunction]
    private static uint DigitTable(long digit, int mutant)
    {
        uint table = 0u;
        for (int c = 0; c < 4; c++)
        {
            long q = (digit + (c - 1)) >> 35;
            if (mutant == MutantNoState2 && q > 1L)
            {
                q = 1L;
            }

            if (mutant == MutantNoStateMinus1 && q < 0L)
            {
                q = 0L;
            }

            table |= (uint)(q + 1L) << (2 * c);
        }

        return table;
    }

    /// <summary>The table of <c>after</c> applied to the result of <c>before</c>.</summary>
    [GpuDeviceFunction]
    private static uint ComposeTables(uint after, uint before)
    {
        uint result = 0u;
        for (int c = 0; c < 4; c++)
        {
            uint mid = (before >> (2 * c)) & 3u;
            result |= ((after >> (int)(2u * mid)) & 3u) << (2 * c);
        }

        return result;
    }

    /// <summary>
    /// Phase 1: per tile of 32 digits (one warp), Garner, center, digits, the carry table of the tile. One block of 1024
    /// threads takes 32 tiles at a time in the library's 32 x 32 layout. Grid row = output.
    /// </summary>
    [GpuKernel]
    public static void SignedFinishDigitsKernel(SignedFinishContext ctx)
    {
        int tid = ThreadIndex.X;
        int tx = tid & 31;
        int ty = tid >> 5;
        int y = BlockIndex.Y;

        int tilesX = ctx.N2 >> 5;
        int tilesY = ctx.N1 >> 5;
        int totalBlocks = tilesX * tilesY;
        int tilesXMask = tilesX - 1;
        int log2TilesX = 31 - (int)Gpu.CountLeadingZeros((uint)tilesX);
        int log2N2 = log2TilesX + 5;

        var sLo = new SharedMemory<uint>(1120);
        var sMid = new SharedMemory<uint>(1120);
        var sHi = new SharedMemory<uint>(1120);

        for (int blockTile = BlockIndex.X; blockTile < totalBlocks; blockTile += GridDimension.X)
        {
            int bx = blockTile & tilesXMask;
            int by = blockTile >> log2TilesX;
            int r0 = bx << 5;
            int c0 = by << 5;
            if (c0 * tilesX + bx >= ctx.Tiles)
            {
                continue;
            }

            // thread (tx, ty): the coefficient r0 + ty of the column c0 + tx, in segment tx at position ty + 2; the
            // two coefficients before the run of segment tx are loaded by the threads with ty < 2
            int jMain = ((c0 + tx) * ctx.N2) + r0 + ty;
            LoadCoefficient(ctx, y, jMain, (tx * 35) + ty + 2, log2N2, sLo, sMid, sHi);
            if (ty < 2)
            {
                LoadCoefficient(ctx, y, jMain - 2, (tx * 35) + ty, log2N2, sLo, sMid, sHi);
            }

            Gpu.SyncThreads();

            int tile = ((c0 + ty) * tilesX) + bx;
            if (tile < ctx.Tiles)
            {
                int slot0 = (ty * 35) + tx + 2;
                ulong lo64Cur = sLo[slot0] | ((ulong)sMid[slot0] << 32);
                long part0 = (long)(lo64Cur & Mask35);
                ulong lo64Prev = sLo[slot0 - 1] | ((ulong)sMid[slot0 - 1] << 32);
                uint hiPrev = sHi[slot0 - 1];
                long part1 = (long)(((lo64Prev >> 35) | ((ulong)hiPrev << 29)) & Mask35);
                int hiPrev2 = (int)sHi[slot0 - 2];
                long part2 = ctx.Mutant == MutantTruncatingSplit ? hiPrev2 / 64 : hiPrev2 >> 6;
                long digit = part0 + part1 + part2;

                uint scan = DigitTable(digit, ctx.Mutant);
                for (int d = 1; d < 32; d <<= 1)
                {
                    uint other = Warp.ShuffleUpSync(0xFFFFFFFFu, scan, (uint)d);
                    if (tx >= d)
                    {
                        scan = ComposeTables(scan, other);
                    }
                }

                int tileBase = (y * ctx.Tiles) + tile;
                ulong bits = (ulong)digit;
                ctx.Digits[(tileBase * 64) + (2 * tx)] = (uint)bits;
                ctx.Digits[(tileBase * 64) + (2 * tx) + 1] = (uint)(bits >> 32);
                if (tx == 31)
                {
                    ctx.Tables[tileBase] = scan;
                }
            }

            Gpu.SyncThreads();
        }
    }

    /// <summary>
    /// Phase 2: one block of 1024 threads per output scans the tile tables and writes the carry into each tile (stored
    /// as c + 1). The carry into tile 0 is 0.
    /// </summary>
    [GpuKernel]
    public static void SignedFinishCarriesKernel(SignedFinishContext ctx)
    {
        int tid = ThreadIndex.X;
        int threads = BlockDimension.X;
        int y = BlockIndex.X;
        var sTab = new SharedMemory<uint>(1024);

        int per = (ctx.Tiles + threads - 1) / threads;
        int begin = tid * per;
        int end = begin + per;
        if (end > ctx.Tiles)
        {
            end = ctx.Tiles;
        }

        uint chunk = IdentityTable;
        for (int t = begin; t < end; t++)
        {
            chunk = ComposeTables(ctx.Tables[(y * ctx.Tiles) + t], chunk);
        }

        sTab[tid] = chunk;
        Gpu.SyncThreads();
        for (int d = 1; d < threads; d <<= 1)
        {
            uint value = sTab[tid];
            if (tid >= d)
            {
                value = ComposeTables(value, sTab[tid - d]);
            }

            Gpu.SyncThreads();
            sTab[tid] = value;
            Gpu.SyncThreads();
        }

        uint carry = 1u;
        if (tid > 0)
        {
            carry = (sTab[tid - 1] >> 2) & 3u;
        }

        for (int t = begin; t < end; t++)
        {
            ctx.CarryIns[(y * ctx.Tiles) + t] = carry;
            carry = (ctx.Tables[(y * ctx.Tiles) + t] >> (int)(2u * carry)) & 3u;
        }
    }

    [GpuDeviceFunction]
    private static uint PackWord35To32(int bitPos, uint vLo, uint vHi)
    {
        int k = (bitPos * 937) >> 15;
        int off = bitPos - (k * 35);
        int kNext = k + 1 < 32 ? k + 1 : 31;
        ulong a = Warp.ShuffleSync(0xFFFFFFFFu, vLo, k) | ((ulong)Warp.ShuffleSync(0xFFFFFFFFu, vHi, k) << 32);
        uint bLo = Warp.ShuffleSync(0xFFFFFFFFu, vLo, kNext);
        return off <= 3 ? (uint)(a >> off) : ((uint)(a >> off) | (bLo << (35 - off)));
    }

    [GpuDeviceFunction]
    private static void StoreWord(SignedFinishContext ctx, int y, int wordIndex, uint value)
    {
        if (wordIndex < ctx.CheckWords)
        {
            if (value != 0u && ctx.Mutant != MutantLowBitCheckSkipped)
            {
                ctx.Fault[0] = 1u;
            }
        }
        else if (wordIndex >= ctx.OutFirst && wordIndex < ctx.OutFirst + ctx.OutWords)
        {
            ctx.Output[(y * ctx.OutStride) + wordIndex - ctx.OutFirst] = value;
        }
    }

    /// <summary>
    /// Phase 3: one warp per tile. Reads its digits, scans their tables again with the carry into the tile known, and
    /// writes the 35 words. Words below <c>CheckWords</c> must be zero (the low-bit check), the others go to the output.
    /// </summary>
    [GpuKernel]
    public static void SignedFinishWordsKernel(SignedFinishContext ctx)
    {
        int y = BlockIndex.Y;
        int warpsPerBlock = BlockDimension.X >> 5;
        int warp = ThreadIndex.X >> 5;
        int lane = ThreadIndex.X & 31;
        for (int tile = (BlockIndex.X * warpsPerBlock) + warp; tile < ctx.Tiles;
            tile += GridDimension.X * warpsPerBlock)
        {
            int tileBase = (y * ctx.Tiles) + tile;
            int at = (tileBase * 64) + (2 * lane);
            long digit = (long)(ctx.Digits[at] | ((ulong)ctx.Digits[at + 1] << 32));
            uint scan = DigitTable(digit, ctx.Mutant);
            for (int d = 1; d < 32; d <<= 1)
            {
                uint other = Warp.ShuffleUpSync(0xFFFFFFFFu, scan, (uint)d);
                if (lane >= d)
                {
                    scan = ComposeTables(scan, other);
                }
            }

            uint carryIn = ctx.CarryIns[tileBase];
            if (ctx.Mutant == MutantNegativeCarryInSkipped && carryIn == 0u)
            {
                carryIn = 1u;
            }
            uint before = Warp.ShuffleUpSync(0xFFFFFFFFu, scan, 1u);
            uint laneCarry = lane == 0 ? carryIn : (before >> (int)(2u * carryIn)) & 3u;
            long final = digit + (long)laneCarry - 1L;
            if (ctx.Mutant == MutantLowBitCheckWithoutCarryIn && ((tile + 1) * 35) <= ctx.CheckWords)
            {
                final = digit;
            }

            ulong field = (ulong)final & Mask35;
            uint vLo = (uint)field;
            uint vHi = (uint)(field >> 32);

            uint word1 = PackWord35To32(lane << 5, vLo, vHi);
            int w2 = 32 + (lane < 3 ? lane : 2);
            uint word2 = PackWord35To32(w2 << 5, vLo, vHi);
            StoreWord(ctx, y, (tile * 35) + lane, word1);
            if (lane < 3)
            {
                StoreWord(ctx, y, (tile * 35) + 32 + lane, word2);
            }
        }
    }
}
