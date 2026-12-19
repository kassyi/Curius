using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// A cooperative kernel that keeps 40 64-bit values alive across a loop, so that it needs more than 64 registers per
/// thread: a block of 1024 threads does not fit on a multiprocessor, one of 256 threads does.
/// </summary>
[SkipSnapshotConsistency]
public static partial class CooperativeRegisterKernels
{
    [GpuKernel(Cooperative = true)]
    public static void ManyRegistersKernel(long[] data, long[] result, int rounds)
    {
        int n = data.Length;
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        long v0 = data[(tid + 0) % n] * 3L + 0;
        long v1 = data[(tid + 1) % n] * 5L + 1;
        long v2 = data[(tid + 2) % n] * 7L + 2;
        long v3 = data[(tid + 3) % n] * 9L + 3;
        long v4 = data[(tid + 4) % n] * 11L + 4;
        long v5 = data[(tid + 5) % n] * 13L + 5;
        long v6 = data[(tid + 6) % n] * 15L + 6;
        long v7 = data[(tid + 7) % n] * 17L + 7;
        long v8 = data[(tid + 8) % n] * 19L + 8;
        long v9 = data[(tid + 9) % n] * 21L + 9;
        long v10 = data[(tid + 10) % n] * 23L + 10;
        long v11 = data[(tid + 11) % n] * 25L + 11;
        long v12 = data[(tid + 12) % n] * 27L + 12;
        long v13 = data[(tid + 13) % n] * 29L + 13;
        long v14 = data[(tid + 14) % n] * 31L + 14;
        long v15 = data[(tid + 15) % n] * 33L + 15;
        long v16 = data[(tid + 16) % n] * 35L + 16;
        long v17 = data[(tid + 17) % n] * 37L + 17;
        long v18 = data[(tid + 18) % n] * 39L + 18;
        long v19 = data[(tid + 19) % n] * 41L + 19;
        long v20 = data[(tid + 20) % n] * 43L + 20;
        long v21 = data[(tid + 21) % n] * 45L + 21;
        long v22 = data[(tid + 22) % n] * 47L + 22;
        long v23 = data[(tid + 23) % n] * 49L + 23;
        long v24 = data[(tid + 24) % n] * 51L + 24;
        long v25 = data[(tid + 25) % n] * 53L + 25;
        long v26 = data[(tid + 26) % n] * 55L + 26;
        long v27 = data[(tid + 27) % n] * 57L + 27;
        long v28 = data[(tid + 28) % n] * 59L + 28;
        long v29 = data[(tid + 29) % n] * 61L + 29;
        long v30 = data[(tid + 30) % n] * 63L + 30;
        long v31 = data[(tid + 31) % n] * 65L + 31;
        long v32 = data[(tid + 32) % n] * 67L + 32;
        long v33 = data[(tid + 33) % n] * 69L + 33;
        long v34 = data[(tid + 34) % n] * 71L + 34;
        long v35 = data[(tid + 35) % n] * 73L + 35;
        long v36 = data[(tid + 36) % n] * 75L + 36;
        long v37 = data[(tid + 37) % n] * 77L + 37;
        long v38 = data[(tid + 38) % n] * 79L + 38;
        long v39 = data[(tid + 39) % n] * 81L + 39;
        for (int round = 0; round < rounds; round++)
        {
            v0 = v0 * v1 + v7;
            v1 = v1 * v2 + v8;
            v2 = v2 * v3 + v9;
            v3 = v3 * v4 + v10;
            v4 = v4 * v5 + v11;
            v5 = v5 * v6 + v12;
            v6 = v6 * v7 + v13;
            v7 = v7 * v8 + v14;
            v8 = v8 * v9 + v15;
            v9 = v9 * v10 + v16;
            v10 = v10 * v11 + v17;
            v11 = v11 * v12 + v18;
            v12 = v12 * v13 + v19;
            v13 = v13 * v14 + v20;
            v14 = v14 * v15 + v21;
            v15 = v15 * v16 + v22;
            v16 = v16 * v17 + v23;
            v17 = v17 * v18 + v24;
            v18 = v18 * v19 + v25;
            v19 = v19 * v20 + v26;
            v20 = v20 * v21 + v27;
            v21 = v21 * v22 + v28;
            v22 = v22 * v23 + v29;
            v23 = v23 * v24 + v30;
            v24 = v24 * v25 + v31;
            v25 = v25 * v26 + v32;
            v26 = v26 * v27 + v33;
            v27 = v27 * v28 + v34;
            v28 = v28 * v29 + v35;
            v29 = v29 * v30 + v36;
            v30 = v30 * v31 + v37;
            v31 = v31 * v32 + v38;
            v32 = v32 * v33 + v39;
            v33 = v33 * v34 + v0;
            v34 = v34 * v35 + v1;
            v35 = v35 * v36 + v2;
            v36 = v36 * v37 + v3;
            v37 = v37 * v38 + v4;
            v38 = v38 * v39 + v5;
            v39 = v39 * v0 + v6;
        }

        result[tid] = v0 ^ v1 ^ v2 ^ v3 ^ v4 ^ v5 ^ v6 ^ v7 ^ v8 ^ v9 ^ v10 ^ v11 ^ v12 ^ v13 ^ v14 ^ v15 ^ v16 ^ v17 ^ v18 ^ v19 ^ v20 ^ v21 ^ v22 ^ v23 ^ v24 ^ v25 ^ v26 ^ v27 ^ v28 ^ v29 ^ v30 ^ v31 ^ v32 ^ v33 ^ v34 ^ v35 ^ v36 ^ v37 ^ v38 ^ v39;
    }
}
