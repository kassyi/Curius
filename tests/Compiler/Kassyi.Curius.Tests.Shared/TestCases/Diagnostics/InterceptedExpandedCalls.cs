using System.Diagnostics;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace InterceptedExpandedCallCases;

public static partial class ExpandedCalls
{
    [GpuDeviceFunction]
    public static int Triple(int a) => a * 3;

    [Conditional("NEVER_DEFINED")]
    public static void Trace(int a)
    {
    }

    [GpuKernel]
    public static void MacroKernel(int[] result)
    {
        int sum = 0;
        Gpu.ForUnroll(0, 4, k => { sum += Triple(k); });
        Trace(sum);
        result[ThreadIndex.X] = sum;
    }

    [GpuKernel]
    public static void ChainKernel(int[] data, int[] result)
    {
        result[ThreadIndex.X] = data.AsStackEnumerable().Sum();
    }
}
