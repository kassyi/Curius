using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.Shared.LanguageFeatures;

namespace Kassyi.Curius.Tests.Cuda.Syntax;

/// <summary>
/// The loops of <see cref="InlineArrayRefForeachKernels"/> that hold a barrier: the variable refers to the same element
/// before and after it. The CPU copy of the kernels keeps that reference on stacks only.
/// </summary>
[SkipSnapshotConsistency("Verified by InlineArrayRefForeachBarrierTests on the GPU")]
public static partial class InlineArrayRefForeachBarrierKernels
{
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void WriteAroundABarrierKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        int digits = 0;
        foreach (ref int cell in blocks[k].Cells)
        {
            cell += k + 1;
            Gpu.SyncThreads();
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }

    // Each turn reads an element of the neighbor after the barrier that follows the neighbor's write
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void ReadAfterABarrierKernel(ForeachBlock[] blocks, int[] output)
    {
        int k = ThreadIndex.X;
        int digits = 0;
        int i = 0;
        foreach (ref readonly int cell in blocks[(k + 1) % 4].Cells)
        {
            blocks[k].Cells[i++] += k + 1;
            Gpu.SyncThreads();
            digits = digits * 100 + cell;
        }

        output[k] = digits;
    }
}
