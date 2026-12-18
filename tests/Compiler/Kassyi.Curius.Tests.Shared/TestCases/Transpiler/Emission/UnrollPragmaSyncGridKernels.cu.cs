using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

[SkipSnapshotConsistency("Emission shapes checked line by line by EmissionShapeTests")]
public static partial class UnrollPragmaSyncGridKernels
{
    [GpuDeviceFunction]
    public static bool TryNext(int[] data, out int value)
    {
        value = data[0];
        return value > 0;
    }

    // A statement of a Gpu.SyncGrid body that returns, or whose out variable moves to the top of the body, is written as
    // a rewritten copy. The copy must keep the pragma of the loop
    [GpuKernel(Cooperative = true)]
    public static void RewrittenLoopsKernel(int[] data)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
#pragma warning disable CURI0033 // Dynamic control flow inside Gpu.Hint.Unroll is the subject of this test
        Gpu.SyncGrid(() =>
        {
            data[tid] = 0;
            Gpu.Hint.Unroll(61);
            for (int i = 0; i < 4; i++)
            {
                data[tid] += i;
                if (data[tid] == 77) return;
            }

            Gpu.Hint.Unroll(62);
            outer:
            while (data[tid] < 20)
            {
                data[tid] += 3;
                if (data[tid] == 11) break outer;
                if (data[tid] == 12) return;
            }

            Gpu.Hint.Unroll(63);
            do
            {
                data[tid]--;
            } while (TryNext(data, out var next) && next < data[tid]);

            data[tid] += 1;
        });
#pragma warning restore CURI0033
    }
}
