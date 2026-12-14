using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public static class SYN17_UnresolvedTargetTypedNewCase
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithUnresolvedTargetTypedNew(int[] data)
    {
        // Sad Path: Unresolvable target type context for new()
        var x = new();
    }
}
