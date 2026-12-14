using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// CURI0011: the body of a loop macro has no loop variable. Such a lambda does not convert to the macro's delegate
// (CS1593), so the call binds to no method and no macro rule sees it; the case records that nothing reports CURI0011.
public static partial class MacroLambdaWithoutParameterKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ForUnrollWithoutParameterKernel(int[] data)
    {
        Gpu.ForUnroll(0, 4, () =>
        {
            data[0] += 1;
        });
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void GridStrideLoopWithoutParameterKernel(int[] data)
    {
        Gpu.GridStrideLoop(data.Length, () =>
        {
            data[0] += 1;
        });
    }
}
