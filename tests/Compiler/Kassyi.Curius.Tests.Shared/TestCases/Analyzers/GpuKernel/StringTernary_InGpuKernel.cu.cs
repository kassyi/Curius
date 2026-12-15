using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.GpuKernel;

public static class CURI_01_StringTernary_InGpuKernel
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void StringTernaryKernel(int[] condition)
    {
        int tid = ThreadIndex.X;
        string result = condition[tid] > 0 ? "Hello" : "World";
    }
}
