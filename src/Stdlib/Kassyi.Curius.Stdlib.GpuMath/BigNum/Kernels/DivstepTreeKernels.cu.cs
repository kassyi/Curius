// ReSharper disable All

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

/// <summary>
/// Kernels of the device divstep tree: the products of 2 x 2 matrices of signed integers and of a matrix by a window
/// <c>(f, g)</c>, all in two's complement, by the three-prime 35-bit number-theoretic transform (this file: unpack,
/// pointwise product, the three-phase finish, the segment guard) and by tiled column sums for short entries
/// (<c>DivstepTreeKernels.Tiled.cu.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// A transform stack holds 8 transforms of length <c>m</c> per prime back to back (slot <c>s</c> at word <c>s m</c>).
/// For <c>m &gt;= 1024</c> limb <c>j = a N2 + b</c> of an operand lies at <c>b N1 + a</c> (the layout of the four-step
/// transform); for <c>m &lt;= 512</c> at <c>j</c> (the single-row transform), which the formula gives with
/// <c>N1 = 1</c>, <c>N2 = m</c>.
/// </para>
/// <para>
/// The sign of an operand enters at the unpack only: the top 35-bit limb of a two's complement field is read signed.
/// The finish lifts each coefficient to 96 bits, centers it (<c>c</c> above <c>H = (P - 1) / 2</c> is <c>c - P</c>),
/// splits it into 35-bit digits with a floor split, and resolves the carries, which lie in <c>{-1, 0, 1, 2}</c>, by
/// scans of their transfer tables: per tile of 32 digits (phase 1), over the tiles (phase 2), then the words with the
/// carry into each tile known (phase 3).
/// </para>
/// </remarks>
[SkipSnapshotConsistency("Tested in separate suites or WIP")]
[ExcludeFromCodeCoverage]
public static partial class DivstepTreeKernels
{
    /// <summary>Unpack kind: four entries of a matrix into four slots.</summary>
    public const int UnpackEntries = 0;

    /// <summary>Unpack kind: the low and high field of the rows f and g into four slots (f low, f high, g low, g high).</summary>
    public const int UnpackRows = 1;

    /// <summary>Unpack kind: the entries into the first four slots, the row fields into the next four (an apply).</summary>
    public const int UnpackApply = 2;

    /// <summary>Row form: two's complement; the high field is signed, the low field unsigned.</summary>
    public const int FormTwosComplement = 0;

    /// <summary>Row form: a magnitude and a sign word (nonzero: negative); both fields carry the sign.</summary>
    public const int FormSignMagnitude = 1;

    private const ulong Mask35 = 0x7FFFFFFFFUL;

    // P = P1 P2 P3 and H = (P - 1) / 2 as 32-bit words
    private const uint PLo = 436207617u;
    private const uint PMid = 1761345538u;
    private const uint PHigh = 1306368001u;
    private const uint HLo = 218103808u;
    private const uint HMid = 3028156417u;
    private const uint HHigh = 653184000u;

    /// <summary>The identity table of the carries: carry c (stored as c + 1) goes to carry c.</summary>
    private const uint IdentityTable = 0xE4u;

    /// <summary>The operands of one unpack launch: slots from <c>SlotFirst</c>, the slot in <c>BlockIndex.Y</c>.</summary>
    public struct DivstepUnpackContext
    {
        [GpuReadOnly]
        public uint[] Entries;

        [GpuReadOnly]
        public uint[] RowsF;

        [GpuReadOnly]
        public uint[] RowsG;

        [GpuReadOnly]
        public uint[] Resolved;

        [GpuReadOnly]
        public uint[] Signs;

        public uint[] Stack1;
        public uint[] Stack2;
        public uint[] Stack3;
        public uint[] Fault;
        public int Kind;
        public int SlotFirst;
        public int M;
        public int N1;
        public int N2;
        public int Log2N2;

        // UnpackEntries: entry e at EntryBase + e EntryWords, two's complement, its top word checked
        public int EntryBase;
        public int EntryWords;

        // UnpackRows: the rows f and g from their bases (or from the resolved window level when ResolveLevelWords > 0),
        // FWords and GWords words available in each; the low field [RowStart, RowStart + LowWords), the high field the
        // next HighWords words
        public int FBase;
        public int GBase;
        public int FWords;
        public int GWords;
        public int ResolveLevelWords;
        public int RowStart;
        public int LowWords;
        public int HighWords;
        public int Form;
    }

    /// <summary>The pointwise product of two 2 x 2 matrices held as slots of the stack.</summary>
    public struct DivstepPointwiseContext
    {
        public uint[] Stack1;
        public uint[] Stack2;
        public uint[] Stack3;
        public int M;
        public int ASlot;
        public int BSlot;
        public int OSlot;
    }

    /// <summary>The three phases of the finish of <c>GridDimension.Y</c> outputs.</summary>
    public struct DivstepFinishContext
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
        public int Log2N2;
        public int Tiles;
        public int LoSlot;
        public int LoStride;
        public int HiSlot;
        public int HiStride;
        public int ShiftLimbs;
        public int OutBase;
        public int OutFirst;
        public int OutWords;
        public int OutStride;
        public int CheckWords;
        public uint InvM1;
        public uint InvM2;
        public uint InvM3;
    }

    /// <summary>The segment guard: the descriptor, the resolved source level and the top words of the matrices.</summary>
    public struct DivstepGuardContext
    {
        [GpuReadOnly]
        public uint[] Descriptor;

        [GpuReadOnly]
        public uint[] Matrices;

        public uint[] Resolved;
        public uint[] Fault;
        public int Nu;
        public int Levels;
        public int LevelWords;
        public int RightBase;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Guard
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The first word of <c>Matrix(level)</c> in the matrix buffer of the tree: four entries per level.</summary>
    [GpuDeviceFunction]
    private static int MatrixOffset(int levelWords, int level) => 4 * ((levelWords * ((1 << level) - 1)) + level);

    [GpuDeviceFunction]
    private static bool IsValidTopWord(uint word) => word == 0u || word == 1u || word == 0xFFFFFFFFu;

    /// <summary>
    /// The first kernel of every segment, one warp: checks <c>Nu &lt; SourceLevel &lt;= Levels</c> (when the segment
    /// has an apply) and the top words of <c>Matrix(0 .. Nu - 1)</c> and of the uploaded matrix (<c>Matrix(0)</c> at
    /// <c>Nu = 0</c>, else <c>RightSubtreeMatrix</c>), and sets the fault word on a failure. Writes the resolved source
    /// level, <c>SourceLevel</c> when it is in range, else <c>Levels</c>, so that no later kernel reads out of range.
    /// </summary>
    [GpuKernel]
    public static void DivstepGuardKernel(DivstepGuardContext ctx)
    {
        int lane = ThreadIndex.X;
        if (lane == 0)
        {
            int source = (int)ctx.Descriptor[0];
            bool inRange = source > ctx.Nu && source <= ctx.Levels;
            if (ctx.Nu < ctx.Levels && !inRange)
            {
                ctx.Fault[0] = 1u;
            }

            ctx.Resolved[0] = inRange ? (uint)source : (uint)ctx.Levels;
        }

        int count = (4 * ctx.Nu) + 4;
        for (int i = lane; i < count; i += 32)
        {
            int at;
            if (i < 4 * ctx.Nu)
            {
                int level = i >> 2;
                int entryWords = (ctx.LevelWords << level) + 1;
                at = MatrixOffset(ctx.LevelWords, level) + ((i & 3) * entryWords) + entryWords - 1;
            }
            else
            {
                int baseWord = ctx.Nu == 0 ? 0 : ctx.RightBase;
                at = baseWord + ((i - (4 * ctx.Nu)) * (ctx.LevelWords + 1)) + ctx.LevelWords;
            }

            if (!IsValidTopWord(ctx.Matrices[at]))
            {
                ctx.Fault[0] = 1u;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Unpack
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Word <paramref name="index"/> of a field of <paramref name="available"/> words, else <paramref name="fill"/>.</summary>
    [GpuDeviceFunction]
    private static uint FieldWord([GpuReadOnly] uint[] source, int baseWord, int available, int index, uint fill) =>
        index < available ? source[baseWord + index] : fill;

    /// <summary>
    /// Limb <c>j</c> (35 bits) of the <c>nw</c>-word field at word <c>start</c> of a row of <c>available</c> words
    /// (words past the row read <c>rowFill</c>); zero from limb <c>ceil(32 nw / 35)</c> on. A signed field has copies of
    /// its sign above its top word and its top limb is sign-extended.
    /// </summary>
    [GpuDeviceFunction]
    private static long FieldLimb(
        [GpuReadOnly] uint[] source, int baseWord, int available, uint rowFill, int start, int nw, bool signedField, int j)
    {
        int limbs = ((nw * 32) + 34) / 35;
        if (j >= limbs)
        {
            return 0L;
        }

        uint fill = 0u;
        if (signedField && (FieldWord(source, baseWord, available, start + nw - 1, rowFill) >> 31) != 0u)
        {
            fill = 0xFFFFFFFFu;
        }

        ulong bitPos = (ulong)(uint)j * 35UL;
        int w = (int)(bitPos >> 5);
        int off = (int)(bitPos & 31UL);
        uint w0 = w < nw ? FieldWord(source, baseWord, available, start + w, rowFill) : fill;
        uint w1 = w + 1 < nw ? FieldWord(source, baseWord, available, start + w + 1, rowFill) : fill;
        uint w2 = w + 2 < nw ? FieldWord(source, baseWord, available, start + w + 2, rowFill) : fill;
        ulong lo64 = w0 | ((ulong)w1 << 32);
        ulong field = lo64 & Mask35;
        if (off != 0)
        {
            field = ((lo64 >> off) | ((ulong)w2 << (64 - off))) & Mask35;
        }

        long value = (long)field;
        if (signedField && j == limbs - 1)
        {
            value = (long)(field << 29) >> 29;
        }

        return value;
    }

    /// <summary>The bases of the rows f and g: explicit, or those of the resolved window level of the tree.</summary>
    [GpuDeviceFunction]
    private static void RowBases(
        [GpuReadOnly] uint[] resolved, int levelWords, int fBase, int gBase, int fWords, int gWords,
        out int f, out int g, out int fAvailable, out int gAvailable)
    {
        f = fBase;
        g = gBase;
        fAvailable = fWords;
        gAvailable = gWords;
        if (levelWords > 0)
        {
            int level = (int)resolved[0];
            f = 2 * levelWords * ((1 << level) - 1);
            g = f + (levelWords << level);
            fAvailable = levelWords << level;
            gAvailable = fAvailable;
        }
    }

    /// <summary>Whether slot <c>SlotFirst + local</c> of the launch holds an entry (else a row field).</summary>
    [GpuDeviceFunction]
    private static bool IsEntrySlot(DivstepUnpackContext ctx, int local) =>
        ctx.Kind == UnpackEntries || (ctx.Kind == UnpackApply && local < 4);

    /// <summary>Limb <c>j</c> of the operand of slot <c>SlotFirst + local</c>.</summary>
    [GpuDeviceFunction]
    private static long OperandLimb(DivstepUnpackContext ctx, int local, int j)
    {
        if (IsEntrySlot(ctx, local))
        {
            int entryBase = ctx.EntryBase + (local * ctx.EntryWords);
            return FieldLimb(ctx.Entries, entryBase, ctx.EntryWords, 0u, 0, ctx.EntryWords, true, j);
        }

        int field = ctx.Kind == UnpackApply ? local - 4 : local;
        RowBases(ctx.Resolved, ctx.ResolveLevelWords, ctx.FBase, ctx.GBase, ctx.FWords, ctx.GWords, out int fBase,
            out int gBase, out int fWords, out int gWords);
        bool isG = field >= 2;
        bool high = (field & 1) != 0;
        int baseWord = isG ? gBase : fBase;
        int rowWords = isG ? gWords : fWords;
        int start = ctx.RowStart + (high ? ctx.LowWords : 0);
        int nw = high ? ctx.HighWords : ctx.LowWords;
        if (ctx.Form == FormSignMagnitude)
        {
            long magnitude = isG
                ? FieldLimb(ctx.RowsG, baseWord, rowWords, 0u, start, nw, false, j)
                : FieldLimb(ctx.RowsF, baseWord, rowWords, 0u, start, nw, false, j);
            uint sign = ctx.Signs[isG ? 1 : 0];
            return sign != 0u ? -magnitude : magnitude;
        }

        // Two's complement: a row shorter than the fields continues with copies of its sign
        uint rowFill = 0u;
        if (rowWords > 0)
        {
            uint top = isG ? ctx.RowsG[baseWord + rowWords - 1] : ctx.RowsF[baseWord + rowWords - 1];
            rowFill = (top >> 31) != 0u ? 0xFFFFFFFFu : 0u;
        }

        return isG
            ? FieldLimb(ctx.RowsG, baseWord, rowWords, rowFill, start, nw, high, j)
            : FieldLimb(ctx.RowsF, baseWord, rowWords, rowFill, start, nw, high, j);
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
    private static void StoreResidues(DivstepUnpackContext ctx, int index, long limb)
    {
        ctx.Stack1[index] = ResidueOf(limb, NttPrimeArithmetic.Prime1, NttPrimeArithmetic.BarrettMagic1);
        ctx.Stack2[index] = ResidueOf(limb, NttPrimeArithmetic.Prime2, NttPrimeArithmetic.BarrettMagic2);
        ctx.Stack3[index] = ResidueOf(limb, NttPrimeArithmetic.Prime3, NttPrimeArithmetic.BarrettMagic3);
    }

    /// <summary>The top-word check of an entry, by one thread of the slot.</summary>
    [GpuDeviceFunction]
    private static void CheckEntryTop(DivstepUnpackContext ctx, int local)
    {
        if (IsEntrySlot(ctx, local) && BlockIndex.X == 0 && ThreadIndex.X == 0)
        {
            int top = ctx.EntryBase + (local * ctx.EntryWords) + ctx.EntryWords - 1;
            if (!IsValidTopWord(ctx.Entries[top]))
            {
                ctx.Fault[0] = 1u;
            }
        }
    }

    /// <summary>
    /// Unpacks the operand of slot <c>SlotFirst + BlockIndex.Y</c> into 35-bit limbs mod the three primes in the
    /// four-step layout (<c>m &gt;= 1024</c>), through 32 x 32 shared tiles. Blocks of 1024 threads.
    /// </summary>
    [GpuKernel]
    public static void DivstepUnpackKernel(DivstepUnpackContext ctx)
    {
        int tid = ThreadIndex.X;
        int tx = tid & 31;
        int ty = tid >> 5;
        int local = BlockIndex.Y;
        int slotBase = (ctx.SlotFirst + local) * ctx.M;
        CheckEntryTop(ctx, local);

        int tilesX = ctx.N2 >> 5;
        int tilesY = ctx.N1 >> 5;
        int totalTiles = tilesX * tilesY;
        int tilesXMask = tilesX - 1;
        int log2TilesX = ctx.Log2N2 - 5;

        var sTileLo = new SharedMemory<uint>(1056);
        var sTileHi = new SharedMemory<uint>(1056);

        for (int tileIdx = BlockIndex.X; tileIdx < totalTiles; tileIdx += GridDimension.X)
        {
            int bx = tileIdx & tilesXMask;
            int by = tileIdx >> log2TilesX;
            int r0 = bx << 5;
            int c0 = by << 5;

            int jIn = ((c0 + ty) << ctx.Log2N2) + (r0 + tx);
            ulong bits = (ulong)OperandLimb(ctx, local, jIn);
            int inSlot = (ty * 33) + tx;
            sTileLo[inSlot] = (uint)bits;
            sTileHi[inSlot] = (uint)(bits >> 32);

            Gpu.SyncThreads();

            int dstIdx = ((r0 + ty) * ctx.N1) + (c0 + tx);
            int outSlot = (tx * 33) + ty;
            long val = (long)(sTileLo[outSlot] | ((ulong)sTileHi[outSlot] << 32));
            StoreResidues(ctx, slotBase + dstIdx, val);

            Gpu.SyncThreads();
        }
    }

    /// <summary>The unpack in natural order for the single-row transform (<c>m &lt;= 512</c>): one thread per limb.</summary>
    [GpuKernel]
    public static void DivstepUnpackRowKernel(DivstepUnpackContext ctx)
    {
        int local = BlockIndex.Y;
        int slotBase = (ctx.SlotFirst + local) * ctx.M;
        CheckEntryTop(ctx, local);
        for (int j = (BlockIndex.X * BlockDimension.X) + ThreadIndex.X; j < ctx.M;
            j += GridDimension.X * BlockDimension.X)
        {
            StoreResidues(ctx, slotBase + j, OperandLimb(ctx, local, j));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Pointwise product
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>O = A B</c> point by point for one prime (grid row <c>BlockIndex.Y</c>): <c>A</c>, <c>B</c> and <c>O</c> are
    /// the 2 x 2 matrices at slots <c>ASlot .. +3</c>, <c>BSlot .. +3</c>, <c>OSlot .. +3</c> (row-major). <c>O</c> may
    /// be <c>A</c> or <c>B</c>: a point is read in full before it is written.
    /// </summary>
    [GpuKernel]
    public static void DivstepPointwiseKernel(DivstepPointwiseContext ctx)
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
        for (int k = (BlockIndex.X * BlockDimension.X) + ThreadIndex.X; k < m; k += stride)
        {
            uint a00 = stack[a0 + k];
            uint a01 = stack[a0 + m + k];
            uint a10 = stack[a0 + (2 * m) + k];
            uint a11 = stack[a0 + (3 * m) + k];
            uint b00 = stack[b0 + k];
            uint b01 = stack[b0 + m + k];
            uint b10 = stack[b0 + (2 * m) + k];
            uint b11 = stack[b0 + (3 * m) + k];
            stack[o0 + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a00, b00, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a01, b10, prime, magic), prime);
            stack[o0 + m + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a00, b01, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a01, b11, prime, magic), prime);
            stack[o0 + (2 * m) + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a10, b00, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a11, b10, prime, magic), prime);
            stack[o0 + (3 * m) + k] = NttPrimeArithmetic.ModAdd(
                NttPrimeArithmetic.ModMulBarrett(a10, b01, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a11, b11, prime, magic), prime);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Finish
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The 96-bit value x in [0, P) centered: x when x &lt;= H, else x - P modulo 2^96.</summary>
    [GpuDeviceFunction]
    private static void CenterLift(uint lo, uint mid, uint high, out uint outLo, out uint outMid, out uint outHigh)
    {
        bool above = high > HHigh || (high == HHigh && (mid > HMid || (mid == HMid && lo > HLo)));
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

    /// <summary>
    /// Coefficient <c>j</c> of output <c>y</c>, lifted and centered (zero outside <c>[0, m)</c>): the low slot plus,
    /// from limb <c>ShiftLimbs</c> on, the high slot shifted by <c>ShiftLimbs</c> limbs, added in the residues.
    /// </summary>
    [GpuDeviceFunction]
    private static void LiftCoefficient(
        DivstepFinishContext ctx, int y, int j, out uint lo, out uint mid, out uint high)
    {
        lo = 0u;
        mid = 0u;
        high = 0u;
        if (j >= 0 && j < ctx.M)
        {
            int idx = ((j & (ctx.N2 - 1)) * ctx.N1) + (j >> ctx.Log2N2);
            int baseLo = (ctx.LoSlot + (y * ctx.LoStride)) * ctx.M;
            uint a1 = ctx.Residues1[baseLo + idx];
            uint a2 = ctx.Residues2[baseLo + idx];
            uint a3 = ctx.Residues3[baseLo + idx];
            if (ctx.HiSlot >= 0 && j >= ctx.ShiftLimbs)
            {
                // The sum is the true coefficient of lo + 2^W' hi, inside the centered range
                int j2 = j - ctx.ShiftLimbs;
                int idx2 = ((j2 & (ctx.N2 - 1)) * ctx.N1) + (j2 >> ctx.Log2N2);
                int baseHi = (ctx.HiSlot + (y * ctx.HiStride)) * ctx.M;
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
            CenterLift(xLo, xMid, xHigh, out lo, out mid, out high);
        }
    }

    /// <summary>
    /// Digit <c>k</c> from the centered coefficients <c>c_k</c>, <c>c_(k-1)</c> and <c>c_(k-2)</c>:
    /// <c>lo35(c_k) + mid35(c_(k-1)) + floor(c_(k-2) / 2^70)</c>.
    /// </summary>
    [GpuDeviceFunction]
    private static long DigitOf(uint lo0, uint mid0, uint lo1, uint mid1, uint high1, uint high2)
    {
        ulong lo64Cur = lo0 | ((ulong)mid0 << 32);
        long part0 = (long)(lo64Cur & Mask35);
        ulong lo64Prev = lo1 | ((ulong)mid1 << 32);
        long part1 = (long)(((lo64Prev >> 35) | ((ulong)high1 << 29)) & Mask35);
        long part2 = (int)high2 >> 6;
        return part0 + part1 + part2;
    }

    /// <summary>The table of one digit: for the carry in c = -1, 0, 1, 2 (stored as c + 1) the carry out, floor((d + c) / 2^35).</summary>
    [GpuDeviceFunction]
    private static uint DigitTable(long digit)
    {
        uint table = 0u;
        for (int c = 0; c < 4; c++)
        {
            long q = (digit + (c - 1)) >> 35;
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

    /// <summary>The inclusive scan of the digit tables over the 32 lanes of a warp (lane 0 first).</summary>
    [GpuDeviceFunction]
    private static uint WarpTableScan(uint table, int lane)
    {
        uint scan = table;
        for (int d = 1; d < 32; d <<= 1)
        {
            uint other = Warp.ShuffleUpSync(0xFFFFFFFFu, scan, (uint)d);
            if (lane >= d)
            {
                scan = ComposeTables(scan, other);
            }
        }

        return scan;
    }

    /// <summary>Phase 1 for one digit of one tile (a whole warp): stores the digit and, from lane 31, the tile's table.</summary>
    [GpuDeviceFunction]
    private static void StoreTileDigit(DivstepFinishContext ctx, int y, int tile, int lane, long digit)
    {
        uint scan = WarpTableScan(DigitTable(digit), lane);
        int tileBase = (y * ctx.Tiles) + tile;
        ulong bits = (ulong)digit;
        ctx.Digits[(tileBase * 64) + (2 * lane)] = (uint)bits;
        ctx.Digits[(tileBase * 64) + (2 * lane) + 1] = (uint)(bits >> 32);
        if (lane == 31)
        {
            ctx.Tables[tileBase] = scan;
        }
    }

    /// <summary>
    /// Phase 1 in the four-step layout (<c>m &gt;= 1024</c>): per tile of 32 digits (one warp), Garner, center, digits,
    /// the carry table of the tile. One block of 1024 threads takes 32 tiles at a time through shared memory. Grid row
    /// = output.
    /// </summary>
    [GpuKernel]
    public static void DivstepFinishDigitsKernel(DivstepFinishContext ctx)
    {
        int tid = ThreadIndex.X;
        int tx = tid & 31;
        int ty = tid >> 5;
        int y = BlockIndex.Y;

        int tilesX = ctx.N2 >> 5;
        int tilesY = ctx.N1 >> 5;
        int totalBlocks = tilesX * tilesY;
        int tilesXMask = tilesX - 1;
        int log2TilesX = ctx.Log2N2 - 5;

        var sLo = new SharedMemory<uint>(1120);
        var sMid = new SharedMemory<uint>(1120);
        var sHi = new SharedMemory<uint>(1120);

        for (int blockTile = BlockIndex.X; blockTile < totalBlocks; blockTile += GridDimension.X)
        {
            int bx = blockTile & tilesXMask;
            int by = blockTile >> log2TilesX;
            int r0 = bx << 5;
            int c0 = by << 5;
            if ((c0 * tilesX) + bx >= ctx.Tiles)
            {
                continue;
            }

            // Thread (tx, ty): coefficient r0 + ty of column c0 + tx, in segment tx at position ty + 2; the two
            // coefficients before the run of segment tx are loaded by the threads with ty < 2
            int jMain = ((c0 + tx) * ctx.N2) + r0 + ty;
            LiftCoefficient(ctx, y, jMain, out uint lo, out uint mid, out uint high);
            int slot = (tx * 35) + ty + 2;
            sLo[slot] = lo;
            sMid[slot] = mid;
            sHi[slot] = high;
            if (ty < 2)
            {
                LiftCoefficient(ctx, y, jMain - 2, out uint loP, out uint midP, out uint highP);
                int slotP = (tx * 35) + ty;
                sLo[slotP] = loP;
                sMid[slotP] = midP;
                sHi[slotP] = highP;
            }

            Gpu.SyncThreads();

            int tile = ((c0 + ty) * tilesX) + bx;
            if (tile < ctx.Tiles)
            {
                int slot0 = (ty * 35) + tx + 2;
                long digit = DigitOf(
                    sLo[slot0], sMid[slot0], sLo[slot0 - 1], sMid[slot0 - 1], sHi[slot0 - 1], sHi[slot0 - 2]);
                StoreTileDigit(ctx, y, tile, tx, digit);
            }

            Gpu.SyncThreads();
        }
    }

    /// <summary>
    /// Phase 1 in natural order (<c>m &lt;= 512</c>): one warp per tile, each lane lifting its own three coefficients.
    /// Grid row = output.
    /// </summary>
    [GpuKernel]
    public static void DivstepFinishDigitsRowKernel(DivstepFinishContext ctx)
    {
        int y = BlockIndex.Y;
        int warpsPerBlock = BlockDimension.X >> 5;
        int warp = ThreadIndex.X >> 5;
        int lane = ThreadIndex.X & 31;
        for (int tile = (BlockIndex.X * warpsPerBlock) + warp; tile < ctx.Tiles;
            tile += GridDimension.X * warpsPerBlock)
        {
            int k = (tile * 32) + lane;
            LiftCoefficient(ctx, y, k, out uint lo0, out uint mid0, out uint high0);
            LiftCoefficient(ctx, y, k - 1, out uint lo1, out uint mid1, out uint high1);
            LiftCoefficient(ctx, y, k - 2, out uint lo2, out uint mid2, out uint high2);
            StoreTileDigit(ctx, y, tile, lane, DigitOf(lo0, mid0, lo1, mid1, high1, high2));
        }
    }

    /// <summary>
    /// Phase 2: one block of 1024 threads per output scans the tile tables and writes the carry into each tile (stored
    /// as c + 1). The carry into tile 0 is 0.
    /// </summary>
    [GpuKernel]
    public static void DivstepFinishCarriesKernel(DivstepFinishContext ctx)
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

    /// <summary>A word of output <c>y</c>: below <c>CheckWords</c> it must be zero (else the fault word is set), in
    /// <c>[OutFirst, OutFirst + OutWords)</c> it goes to the output, above it is dropped.</summary>
    [GpuDeviceFunction]
    private static void StoreWord(DivstepFinishContext ctx, int y, int wordIndex, uint value)
    {
        if (wordIndex < ctx.CheckWords)
        {
            if (value != 0u)
            {
                ctx.Fault[0] = 1u;
            }
        }
        else if (wordIndex >= ctx.OutFirst && wordIndex < ctx.OutFirst + ctx.OutWords)
        {
            ctx.Output[ctx.OutBase + (y * ctx.OutStride) + wordIndex - ctx.OutFirst] = value;
        }
    }

    /// <summary>
    /// Phase 3: one warp per tile. Reads its digits, scans their tables again with the carry into the tile known, and
    /// writes the 35 words of the tile.
    /// </summary>
    [GpuKernel]
    public static void DivstepFinishWordsKernel(DivstepFinishContext ctx)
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
            uint scan = WarpTableScan(DigitTable(digit), lane);

            uint carryIn = ctx.CarryIns[tileBase];
            uint before = Warp.ShuffleUpSync(0xFFFFFFFFu, scan, 1u);
            uint laneCarry = lane == 0 ? carryIn : (before >> (int)(2u * carryIn)) & 3u;
            long final = digit + (long)laneCarry - 1L;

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
