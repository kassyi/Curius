using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

// CURI0003 for a spread element of an array local that a goto jumps over
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class SpreadAcrossJumpKernels
{
    [GpuKernel]
    public static void SpreadArrayUnderJumpKernel(int[] data, int[] a, int skip)
    {
        if (skip != 0)
        {
            goto Done;
        }

        int[] s = [.. data];
        a[0] = s[0];
    Done:;
    }
}
