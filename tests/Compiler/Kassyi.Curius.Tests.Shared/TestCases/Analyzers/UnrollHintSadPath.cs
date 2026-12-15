using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public class UnrollHintSadPath
{
    [GpuKernel]
    public static void KernelMethod()
    {
        // Misplaced hint (CURI0017)
        Gpu.Hint.Unroll();
        int a = 0;

        // Invalid factor (CURI0016)
        Gpu.Hint.Unroll(-1);
        for (int i = 0; i < 10; i++)
        {
        }
    }
}
