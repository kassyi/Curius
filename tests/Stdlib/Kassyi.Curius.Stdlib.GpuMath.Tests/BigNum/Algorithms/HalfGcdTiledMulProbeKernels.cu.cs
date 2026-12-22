using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

// Timing baseline kernels of the device divstep tree (#2846): count products of n words each, as tiles of (K columns) x (C rows of
// i). A block loads a[i0, i0 + C) and the b words its columns need into shared memory (zero outside [0, n)), and each
// thread sums C word products for its column, branch-free. Partial column sums go to a scratch array; a second kernel
// adds the partials of each column into the 96-bit column format of HalfGcdNodeProbeKernels.BatchColumnCarryKernel.
[SkipSnapshotConsistency("Timing baseline of the device divstep tree")]
[ExcludeFromCodeCoverage]
public static partial class HalfGcdTiledMulProbeKernels
{
    /// <summary>
    /// Block (p, kTile, chunk): columns k0 + t of product p, rows i in [chunk C, chunk C + C); writes 3 words per column
    /// at partials[3 ((p chunks + chunk) width + k)], width = 2n - 1.
    /// </summary>
    [GpuKernel]
    public static void TiledColumnPartialKernel(uint[] partials, uint[] a, uint[] b, int n, int chunk, int kTiles,
        int chunks)
    {
        var sa = new SharedMemory<uint>(512);
        var sb = new SharedMemory<uint>(1024);
        int block = BlockIndex.X;
        int perProduct = kTiles * chunks;
        int p = block / perProduct;
        int rest = block - p * perProduct;
        int kTile = rest / chunks;
        int c = rest - kTile * chunks;
        int tid = ThreadIndex.X;
        int threads = BlockDimension.X;
        int k0 = kTile * threads;
        int i0 = c * chunk;
        int baseWord = p * n;

        // a[i0 + ii] for ii < chunk; b[jb + jj] for jj < threads + chunk - 1, jb = k0 - i0 - chunk + 1
        for (int ii = tid; ii < chunk; ii += threads)
        {
            int i = i0 + ii;
            sa[ii] = i < n ? a[baseWord + i] : 0u;
        }

        int jb = k0 - i0 - chunk + 1;
        int bLength = threads + chunk - 1;
        for (int jj = tid; jj < bLength; jj += threads)
        {
            int j = jb + jj;
            sb[jj] = j >= 0 && j < n ? b[baseWord + j] : 0u;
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

        int width = 2 * n - 1;
        int k = k0 + tid;
        if (k < width)
        {
            ulong low = accLo + (accHi << 32);
            uint over = (uint)(accHi >> 32) + (low < accLo ? 1u : 0u);
            int at = 3 * ((p * chunks + c) * width + k);
            partials[at] = (uint)low;
            partials[at + 1] = (uint)(low >> 32);
            partials[at + 2] = over;
        }
    }

    /// <summary>
    /// One block per product, n threads (n at most 1024): thread t sums columns t and t + n (n word products in all),
    /// the column sums stay in shared memory, and the block resolves the carries: the whole product in one launch.
    /// </summary>
    [GpuKernel]
    public static void FusedSmallProductKernel(uint[] result, uint[] a, uint[] b, int n)
    {
        var sa = new SharedMemory<uint>(1024);
        var sb = new SharedMemory<uint>(1024);
        var cols = new SharedMemory<uint>(6144);
        var map0 = new SharedMemory<uint>(1024);
        var map1 = new SharedMemory<uint>(1024);
        int p = BlockIndex.X;
        int tid = ThreadIndex.X;
        int baseWord = p * n;
        sa[tid] = a[baseWord + tid];
        sb[tid] = b[baseWord + tid];
        Gpu.SyncThreads();

        // Column tid: i from 0 to tid; column tid + n: i from tid + 1 to n - 1
        for (int half = 0; half < 2; half++)
        {
            int k = tid + half * n;
            int lo = half == 0 ? 0 : tid + 1;
            int hi = half == 0 ? tid : n - 1;
            ulong accLo = 0;
            ulong accHi = 0;
            for (int i = lo; i <= hi; i++)
            {
                ulong q = (ulong)sa[i] * sb[k - i];
                accLo += (uint)q;
                accHi += q >> 32;
            }

            ulong low = accLo + (accHi << 32);
            uint over = (uint)(accHi >> 32) + (low < accLo ? 1u : 0u);
            cols[3 * k] = (uint)low;
            cols[3 * k + 1] = (uint)(low >> 32);
            cols[3 * k + 2] = over;
        }

        Gpu.SyncThreads();

        // Words 2 tid and 2 tid + 1, with the carry-select scan of HalfGcdNodeProbeKernels.BatchColumnCarryKernel
        int words = 2 * n;
        int begin = 2 * tid;
        int end = begin + 2;
        uint c0 = 0;
        uint c1 = 1;
        for (int w = begin; w < end; w++)
        {
            ulong s = 0;
            if (w < 2 * n - 1)
            {
                s += cols[3 * w];
            }

            if (w >= 1 && w <= 2 * n - 1)
            {
                s += cols[3 * (w - 1) + 1];
            }

            if (w >= 2 && w <= 2 * n)
            {
                s += cols[3 * (w - 2) + 2];
            }

            ulong s0 = s + c0;
            c0 = (uint)(s0 >> 32);
            ulong s1 = s + c1;
            c1 = (uint)(s1 >> 32);
        }

        map0[tid] = c0;
        map1[tid] = c1;
        Gpu.SyncThreads();
        for (int d = 1; d < n; d *= 2)
        {
            uint a0 = map0[tid];
            uint a1 = map1[tid];
            uint b0 = 0;
            uint b1 = 1;
            if (tid >= d)
            {
                b0 = map0[tid - d];
                b1 = map1[tid - d];
            }

            Gpu.SyncThreads();
            map0[tid] = b0 == 0 ? a0 : a1;
            map1[tid] = b1 == 0 ? a0 : a1;
            Gpu.SyncThreads();
        }

        uint carry = tid == 0 ? 0u : map0[tid - 1];
        for (int w = begin; w < end; w++)
        {
            ulong s = 0;
            if (w < 2 * n - 1)
            {
                s += cols[3 * w];
            }

            if (w >= 1 && w <= 2 * n - 1)
            {
                s += cols[3 * (w - 1) + 1];
            }

            if (w >= 2 && w <= 2 * n)
            {
                s += cols[3 * (w - 2) + 2];
            }

            s += carry;
            result[p * words + w] = (uint)s;
            carry = (uint)(s >> 32);
        }
    }

    /// <summary>Thread (p, k): the sum of the chunk partials of column k as 96 bits in cols[3 (p (2n) + k)].</summary>
    [GpuKernel]
    public static void TiledColumnReduceKernel(uint[] cols, uint[] partials, int n, int count, int chunks)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int width = 2 * n - 1;
        if (t >= count * width)
        {
            return;
        }

        int p = t / width;
        int k = t - p * width;
        ulong low = 0;
        uint over = 0;
        for (int c = 0; c < chunks; c++)
        {
            int at = 3 * ((p * chunks + c) * width + k);
            ulong part = partials[at] | ((ulong)partials[at + 1] << 32);
            low += part;
            if (low < part)
            {
                over++;
            }

            over += partials[at + 2];
        }

        int o = 3 * (p * 2 * n + k);
        cols[o] = (uint)low;
        cols[o + 1] = (uint)(low >> 32);
        cols[o + 2] = over;
    }
}
