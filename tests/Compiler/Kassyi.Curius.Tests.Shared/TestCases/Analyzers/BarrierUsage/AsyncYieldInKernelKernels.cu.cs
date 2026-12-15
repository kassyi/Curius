using System.Collections.Generic;
using System.Threading.Tasks;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class AsyncYieldInKernelKernels
{
    // CURI0046: async kernel is prohibited
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static async Task AsyncKernel()
    {
        await Task.Delay(1);
    }

    // CURI0046: yield return kernel is prohibited
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static IEnumerable<int> YieldKernel()
    {
        yield return 42;
    }
}
