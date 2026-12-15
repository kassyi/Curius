using Kassyi.Curius.Core;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.Shared.Runtime;

public static partial class ParallelReductionExecutionKernels
{
    [GpuKernel]
    public static void IntParallelSum(int[] data, int[] result)
    {
        int sum = data.AsStackEnumerable().AsParallel().Sum();
        
        if (ThreadIndex.X == 0)
        {
            result[BlockIndex.X] = sum;
        }
    }
}
