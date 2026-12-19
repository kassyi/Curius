using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

[SkipSnapshotConsistency("Emission shapes checked line by line by EmissionShapeTests")]
public static partial class UnrollPragmaMisplacedKernels
{
    // The hint is not followed by a loop: neither the loop inside the if statement nor the one after it is its loop
    [GpuKernel]
    public static void HintBeforeIfKernel(int[] data)
    {
        int acc = 0;
#pragma warning disable CURI0017 // The hint that precedes no loop is the subject of this test
        Gpu.Hint.Unroll(41);
#pragma warning restore CURI0017
        if (data[0] > 0)
        {
            for (int i = 0; i < 4; i++)
            {
                acc += i;
            }
        }

        for (int j = 0; j < 4; j++)
        {
            acc += j;
        }

        data[1] = acc;
    }
}
