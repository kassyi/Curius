using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class LockStatementInKernelKernels
{
    private static readonly object s_gate = new();

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void LockStatementKernel(int[] buffer)
    {
        // CURI0047: lock statement is prohibited in GPU kernels
        lock (s_gate)
        {
            buffer[0] = 42;
        }
    }
}
