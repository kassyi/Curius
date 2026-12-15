using System.Threading;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public static class SYN_49_UnsupportedInterlockedOverload
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithUnsupportedInterlocked(object[] refs, object val)
    {
        Interlocked.Exchange(ref refs[0], val);
    }
}
