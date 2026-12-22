using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

// Timing baseline kernels of the device divstep tree (#2846): count products of n words each in one launch pair (one thread per
// column, then one block per product for the carries)
[SkipSnapshotConsistency("Timing baseline of the device divstep tree")]
[ExcludeFromCodeCoverage]
public static partial class HalfGcdNodeProbeKernels
{
    /// <summary>Product p, column k: the sum of a[p n + i] b[p n + k - i] as 96 bits in cols[3 (p (2n) + k) ..].</summary>
    [GpuKernel]
    public static void BatchColumnSumKernel(uint[] cols, uint[] a, uint[] b, int n, int count)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int width = 2 * n - 1;
        if (t >= count * width)
        {
            return;
        }

        int p = t / width;
        int k = t - p * width;
        int baseWord = p * n;
        int lo = k - n + 1;
        if (lo < 0)
        {
            lo = 0;
        }

        int hi = k < n - 1 ? k : n - 1;
        ulong acc = 0;
        uint over = 0;
        for (int i = lo; i <= hi; i++)
        {
            ulong q = (ulong)a[baseWord + i] * b[baseWord + k - i];
            acc += q;
            if (acc < q)
            {
                over++;
            }
        }

        int c = 3 * (p * 2 * n + k);
        cols[c] = (uint)acc;
        cols[c + 1] = (uint)(acc >> 32);
        cols[c + 2] = over;
    }

    /// <summary>The 2n words of product p (block p) from its column sums.</summary>
    [GpuKernel]
    public static void BatchColumnCarryKernel(uint[] result, uint[] cols, int n)
    {
        int words = 2 * n;
        int p = BlockIndex.X;
        int colBase = 3 * p * words;
        int outBase = p * words;
        int tid = ThreadIndex.X;
        int threads = BlockDimension.X;
        int per = (words + threads - 1) / threads;
        int begin = tid * per;
        int end = begin + per;
        if (end > words)
        {
            end = words;
        }

        var map0 = new SharedMemory<uint>(1024);
        var map1 = new SharedMemory<uint>(1024);
        uint c0 = 0;
        uint c1 = 1;
        for (int w = begin; w < end; w++)
        {
            ulong s = WordSum(cols, colBase, n, w);
            ulong s0 = s + c0;
            c0 = (uint)(s0 >> 32);
            ulong s1 = s + c1;
            c1 = (uint)(s1 >> 32);
        }

        map0[tid] = c0;
        map1[tid] = c1;
        Gpu.SyncThreads();
        for (int d = 1; d < threads; d *= 2)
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
            ulong s = WordSum(cols, colBase, n, w) + carry;
            result[outBase + w] = (uint)s;
            carry = (uint)(s >> 32);
        }
    }

    [GpuDeviceFunction]
    private static ulong WordSum(uint[] cols, int colBase, int n, int w) =>
        (ColumnTotal(cols, colBase, n, w) & 0xFFFFFFFFUL) + (ColumnTotal(cols, colBase, n, w - 1) >> 32);

    [GpuDeviceFunction]
    private static ulong ColumnTotal(uint[] cols, int colBase, int n, int w)
    {
        ulong t = 0;
        if (w >= 0 && w < 2 * n - 1)
        {
            t += cols[colBase + 3 * w];
        }

        if (w >= 1 && w <= 2 * n - 1)
        {
            t += cols[colBase + 3 * (w - 1) + 1];
        }

        if (w >= 2 && w <= 2 * n)
        {
            t += cols[colBase + 3 * (w - 2) + 2];
        }

        return t;
    }
}
