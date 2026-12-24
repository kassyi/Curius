// ReSharper disable All

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

// The tiled column-sum products of short entries (n = W / 32 words). An entry of n + 1 words is U + t B, B = 2^(32 n),
// U its low n words and t its top word read signed; a window row of 2n words splits at W into a low half (U, t = 0) and
// a high half (U, t = -(sign bit)). Then (U_a + t_a B)(U_b + t_b B) = U_a U_b + B (t_a U_b + t_b U_a) + t_a t_b B^2: the
// unsigned n x n products run as tiled partial column sums, and the signed terms, single words per column, are added
// when the partials are reduced into signed 96-bit column sums. The carry splits each column sum in two levels, so the
// carries stay in {-1, 0, 1}, and a carry-select scan over the three carry-ins resolves them in one block per output.
public static partial class DivstepTreeKernels
{
    /// <summary>Tiled operation: the apply of a matrix to the window, two rows.</summary>
    public const int TiledApply = 0;

    /// <summary>Tiled operation: the compose <c>R L</c> of two matrices, four entries.</summary>
    public const int TiledCompose = 1;

    /// <summary>The arguments of the three kernels of a tiled operation (8 products of <c>n</c>-word operands).</summary>
    public struct DivstepTiledContext
    {
        [GpuReadOnly]
        public uint[] Matrices;

        [GpuReadOnly]
        public uint[] Windows;

        [GpuReadOnly]
        public uint[] Resolved;

        public uint[] Partials;
        public uint[] Columns;
        public uint[] Output;
        public uint[] Fault;
        public int Kind;
        public int N;
        public int EntryWords;

        // Apply: the matrix at ABase. Compose: R at ABase, L at BBase.
        public int ABase;
        public int BBase;

        // Apply: the rows f and g at FBase and GBase, or those of the resolved window level when ResolveLevelWords > 0
        public int FBase;
        public int GBase;
        public int ResolveLevelWords;

        // The partial column sums: rows of Chunk words of a, KTiles tiles of BlockDimension.X columns, Chunks chunks
        public int Chunk;
        public int KTiles;
        public int Chunks;

        // Columns and words per output: 2n (apply), 2n + 1 (compose)
        public int ColumnCount;
        public int Outputs;
        public int OutBase;
        public int OutStride;
        public int OutFirst;
        public int OutWords;
        public int CheckWords;
        public int ChunkWords;
    }

    /// <summary>
    /// The first word of operand a of product <c>p</c> in the matrix buffer. Apply, row r: products 4r .. 4r + 3 are
    /// <c>M_r0 f_lo</c>, <c>M_r1 g_lo</c>, <c>M_r0 f_hi</c>, <c>M_r1 g_hi</c>. Compose, entry y = 2i + j: products 2y and
    /// 2y + 1 are <c>R_i0 L_0j</c> and <c>R_i1 L_1j</c>.
    /// </summary>
    [GpuDeviceFunction]
    private static int TiledOperandA(DivstepTiledContext ctx, int p)
    {
        if (ctx.Kind == TiledApply)
        {
            return ctx.ABase + (((2 * (p >> 2)) + (p & 1)) * ctx.EntryWords);
        }

        int i = p >> 2;
        return ctx.ABase + (((2 * i) + (p & 1)) * ctx.EntryWords);
    }

    /// <summary>The first word of operand b of product <c>p</c>: a window half (apply) or an entry of L (compose).</summary>
    [GpuDeviceFunction]
    private static int TiledOperandB(DivstepTiledContext ctx, int p, int fBase, int gBase)
    {
        if (ctx.Kind == TiledApply)
        {
            int row = (p & 1) == 0 ? fBase : gBase;
            return row + ((p & 2) != 0 ? ctx.N : 0);
        }

        int j = (p >> 1) & 1;
        return ctx.BBase + (((2 * (p & 1)) + j) * ctx.EntryWords);
    }

    [GpuDeviceFunction]
    private static uint TiledWordB(DivstepTiledContext ctx, int at) =>
        ctx.Kind == TiledApply ? ctx.Windows[at] : ctx.Matrices[at];

    /// <summary>
    /// Block (p, kTile, chunk): the unsigned partial column sums <c>sum U_a[i] U_b[k - i]</c> of product p over the rows
    /// i of the chunk, columns <c>kTile BlockDimension.X + t</c>, written as 3 words per column at
    /// <c>Partials[3 ((p Chunks + chunk) (2n - 1) + k)]</c>.
    /// </summary>
    [GpuKernel]
    public static void DivstepTiledPartialKernel(DivstepTiledContext ctx)
    {
        var sa = new SharedMemory<uint>(512);
        var sb = new SharedMemory<uint>(1024);
        int block = BlockIndex.X;
        int perProduct = ctx.KTiles * ctx.Chunks;
        int p = block / perProduct;
        int rest = block - (p * perProduct);
        int kTile = rest / ctx.Chunks;
        int c = rest - (kTile * ctx.Chunks);
        int tid = ThreadIndex.X;
        int threads = BlockDimension.X;
        int n = ctx.N;
        int chunk = ctx.Chunk;
        int k0 = kTile * threads;
        int i0 = c * chunk;
        RowBases(ctx.Resolved, ctx.ResolveLevelWords, ctx.FBase, ctx.GBase, 0, 0, out int fBase, out int gBase,
            out int fWords, out int gWords);
        int aBase = TiledOperandA(ctx, p);
        int bBase = TiledOperandB(ctx, p, fBase, gBase);

        for (int ii = tid; ii < chunk; ii += threads)
        {
            int i = i0 + ii;
            sa[ii] = i < n ? ctx.Matrices[aBase + i] : 0u;
        }

        int jb = k0 - i0 - chunk + 1;
        int bLength = threads + chunk - 1;
        for (int jj = tid; jj < bLength; jj += threads)
        {
            int j = jb + jj;
            sb[jj] = j >= 0 && j < n ? TiledWordB(ctx, bBase + j) : 0u;
        }

        Gpu.SyncThreads();
        ulong accLo = 0;
        ulong accHi = 0;
        int top = tid + chunk - 1;
        for (int ii = 0; ii < chunk; ii++)
        {
            ulong q = (ulong)sa[ii] * sb[top - ii];
            accLo += (uint)q;
            accHi += q >> 32;
        }

        int width = (2 * n) - 1;
        int k = k0 + tid;
        if (k < width)
        {
            ulong low = accLo + (accHi << 32);
            uint over = (uint)(accHi >> 32) + (low < accLo ? 1u : 0u);
            int at = 3 * ((((p * ctx.Chunks) + c) * width) + k);
            ctx.Partials[at] = (uint)low;
            ctx.Partials[at + 1] = (uint)(low >> 32);
            ctx.Partials[at + 2] = over;
        }
    }

    /// <summary>Adds the partial column sums of product <c>p</c> at column <c>k</c> to the 128-bit sum (hi, lo).</summary>
    [GpuDeviceFunction]
    private static void AddProductColumn(DivstepTiledContext ctx, int p, int k, ref ulong lo, ref long hi)
    {
        int width = (2 * ctx.N) - 1;
        if (k < 0 || k >= width)
        {
            return;
        }

        for (int c = 0; c < ctx.Chunks; c++)
        {
            int at = 3 * ((((p * ctx.Chunks) + c) * width) + k);
            ulong part = ctx.Partials[at] | ((ulong)ctx.Partials[at + 1] << 32);
            lo += part;
            if (lo < part)
            {
                hi++;
            }

            hi += ctx.Partials[at + 2];
        }
    }

    /// <summary>Adds a signed 64-bit value to the 128-bit sum (hi, lo).</summary>
    [GpuDeviceFunction]
    private static void AddSigned(long value, ref ulong lo, ref long hi)
    {
        ulong v = (ulong)value;
        lo += v;
        if (lo < v)
        {
            hi++;
        }

        if (value < 0L)
        {
            hi--;
        }
    }

    /// <summary>
    /// Thread (y, k): the signed column sum k of output y, the partials of its two (compose) or four (apply) products
    /// and the signed terms <c>B (t_a U_b + t_b U_a)</c> and <c>t_a t_b B^2</c>, as 3 words (the top one signed) at
    /// <c>Columns[3 (y ColumnCount + k)]</c>. The apply keeps columns below <c>2n</c>: the rest only reaches words that
    /// the apply drops.
    /// </summary>
    [GpuKernel]
    public static void DivstepTiledColumnKernel(DivstepTiledContext ctx)
    {
        int t = (BlockIndex.X * BlockDimension.X) + ThreadIndex.X;
        if (t >= ctx.Outputs * ctx.ColumnCount)
        {
            return;
        }

        int y = t / ctx.ColumnCount;
        int k = t - (y * ctx.ColumnCount);
        int n = ctx.N;
        ulong lo = 0;
        long hi = 0;
        RowBases(ctx.Resolved, ctx.ResolveLevelWords, ctx.FBase, ctx.GBase, 0, 0, out int fBase, out int gBase,
            out int fWords, out int gWords);
        if (ctx.Kind == TiledApply)
        {
            int p0 = 4 * y;
            AddProductColumn(ctx, p0, k, ref lo, ref hi);
            AddProductColumn(ctx, p0 + 1, k, ref lo, ref hi);
            AddProductColumn(ctx, p0 + 2, k - n, ref lo, ref hi);
            AddProductColumn(ctx, p0 + 3, k - n, ref lo, ref hi);
            if (k >= n && k < 2 * n)
            {
                // B t_a U_b of the low products (t_b = 0); the terms of the high products land at 2n and above
                int i = k - n;
                for (int q = 0; q < 2; q++)
                {
                    int aBase = TiledOperandA(ctx, p0 + q);
                    int bBase = TiledOperandB(ctx, p0 + q, fBase, gBase);
                    long ta = (int)ctx.Matrices[aBase + n];
                    AddSigned(ta * (long)ctx.Windows[bBase + i], ref lo, ref hi);
                }
            }
        }
        else
        {
            for (int q = 0; q < 2; q++)
            {
                int p = (2 * y) + q;
                AddProductColumn(ctx, p, k, ref lo, ref hi);
                int aBase = TiledOperandA(ctx, p);
                int bBase = TiledOperandB(ctx, p, fBase, gBase);
                long ta = (int)ctx.Matrices[aBase + n];
                long tb = (int)ctx.Matrices[bBase + n];
                if (k >= n && k < 2 * n)
                {
                    int i = k - n;
                    AddSigned(ta * (long)ctx.Matrices[bBase + i], ref lo, ref hi);
                    AddSigned(tb * (long)ctx.Matrices[aBase + i], ref lo, ref hi);
                }
                else if (k == 2 * n)
                {
                    AddSigned(ta * tb, ref lo, ref hi);
                }
            }
        }

        int o = 3 * ((y * ctx.ColumnCount) + k);
        ctx.Columns[o] = (uint)lo;
        ctx.Columns[o + 1] = (uint)(lo >> 32);
        ctx.Columns[o + 2] = (uint)hi;
    }

    /// <summary>
    /// <c>d_w = lo32(col_w) + mid32(col_(w-1)) + top(col_(w-2))</c>, the column sums that reach word w, with the top word
    /// signed; columns outside <c>[0, ColumnCount)</c> are zero.
    /// </summary>
    [GpuDeviceFunction]
    private static long TiledWordSum(DivstepTiledContext ctx, int baseColumn, int w)
    {
        long d = 0;
        if (w >= 0 && w < ctx.ColumnCount)
        {
            d += ctx.Columns[3 * (baseColumn + w)];
        }

        if (w >= 1 && w - 1 < ctx.ColumnCount)
        {
            d += ctx.Columns[(3 * (baseColumn + w - 1)) + 1];
        }

        if (w >= 2 && w - 2 < ctx.ColumnCount)
        {
            d += (int)ctx.Columns[(3 * (baseColumn + w - 2)) + 2];
        }

        return d;
    }

    /// <summary>
    /// The second level of the split: <c>s_w = (d_w mod 2^32) + floor(d_(w-1) / 2^32)</c>, in <c>[-1, 2^32 + 1]</c>, so
    /// that the carries of <c>s_w + c</c> stay in <c>{-1, 0, 1}</c>.
    /// </summary>
    [GpuDeviceFunction]
    private static long TiledSplitWord(DivstepTiledContext ctx, int baseColumn, int w) =>
        (TiledWordSum(ctx, baseColumn, w) & 0xFFFFFFFFL) + (TiledWordSum(ctx, baseColumn, w - 1) >> 32);

    /// <summary>The table of one word: for the carry in c = -1, 0, 1 (stored as c + 1) the carry out, floor((s + c) / 2^32).</summary>
    [GpuDeviceFunction]
    private static uint TiledWordTable(long s)
    {
        uint table = 0u;
        for (int c = 0; c < 4; c++)
        {
            long q = (s + (c - 1)) >> 32;
            table |= (uint)(q + 1L) << (2 * c);
        }

        return table;
    }

    [GpuDeviceFunction]
    private static void StoreTiledWord(DivstepTiledContext ctx, int y, int w, uint value)
    {
        if (w < ctx.CheckWords)
        {
            if (value != 0u)
            {
                ctx.Fault[0] = 1u;
            }
        }
        else if (w >= ctx.OutFirst && w < ctx.OutFirst + ctx.OutWords)
        {
            ctx.Output[ctx.OutBase + (y * ctx.OutStride) + w - ctx.OutFirst] = value;
        }
    }

    /// <summary>
    /// One block per output: each thread takes <c>ChunkWords</c> words, composes their carry tables, the block scans the
    /// tables of the chunks, and each thread writes its words with the carry into its chunk known. Words below
    /// <c>CheckWords</c> must be zero (the low-bit check of the apply).
    /// </summary>
    [GpuKernel]
    public static void DivstepTiledCarryKernel(DivstepTiledContext ctx)
    {
        int tid = ThreadIndex.X;
        int threads = BlockDimension.X;
        int y = BlockIndex.X;
        int baseColumn = y * ctx.ColumnCount;
        var sTab = new SharedMemory<uint>(1024);

        int begin = tid * ctx.ChunkWords;
        int end = begin + ctx.ChunkWords;
        if (end > ctx.ColumnCount)
        {
            end = ctx.ColumnCount;
        }

        uint chunk = IdentityTable;
        for (int w = begin; w < end; w++)
        {
            chunk = ComposeTables(TiledWordTable(TiledSplitWord(ctx, baseColumn, w)), chunk);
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

        for (int w = begin; w < end; w++)
        {
            long v = TiledSplitWord(ctx, baseColumn, w) + (long)carry - 1L;
            StoreTiledWord(ctx, y, w, (uint)v);
            carry = (uint)((v >> 32) + 1L);
        }
    }
}
