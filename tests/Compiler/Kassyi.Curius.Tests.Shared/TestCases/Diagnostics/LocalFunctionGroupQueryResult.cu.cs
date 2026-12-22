using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

[SkipSnapshotConsistency("A rejected form: LocalFunctionResultDiagnosticsTests checks the diagnostic")]
public static partial class LocalFunctionGroupQueryResultKernels
{
    [GpuKernel]
    public static void GroupKernel(int[] a, int[] dst)
    {
        int t = ThreadIndex.X;
        StackEnumerable<ArrayEnumerator<int>, int> Even(int k) => k == 0 ? a.AsStackEnumerable() : Odd(k - 1);
        StackEnumerable<ArrayEnumerator<int>, int> Odd(int k) => k == 0 ? a.AsStackEnumerable() : Even(k - 1);
        dst[t] = Even(t & 3).Count();
    }
}
