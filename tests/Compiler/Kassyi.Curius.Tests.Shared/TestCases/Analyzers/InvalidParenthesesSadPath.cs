using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public static partial class SYN91_92_InvalidParenthesesSadPathCase
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithUnsupportedSyntaxInParentheses(int[] data)
    {
        // Sad Path: Unsupported syntax wrapped inside parentheses
        var obj = (new object());
        data[0] = 1;
    }
}
