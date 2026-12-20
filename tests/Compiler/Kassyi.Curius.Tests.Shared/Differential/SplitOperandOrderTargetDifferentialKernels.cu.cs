using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels whose deconstruction has a split point (a warp shuffle) in the value or in a later target: C# evaluates the
/// parts of every target (the array and the index of an element) from left to right before the value, and stores
/// after it, so a value that reassigns the array or the index does not move the element. Every shuffle reads the
/// calling lane, so the C# of each lane alone defines the result. Each kernel has a twin that reads
/// <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack models.
/// </summary>
public static partial class SplitOperandOrderTargetDifferentialKernels
{
    public const uint Full = 0xFFFFFFFFu;

    // The value reassigns the array of the target: result[t] gets the 5 and the log keeps its 0
    [GpuKernel]
    public static void ArrayDeconstructionTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int[] arr = result;
        int x;
        (arr[t], x) = ((arr = log)[t] + Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    [GpuKernel]
    public static void ArrayDeconstructionTargetWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int[] arr = result;
        int x;
        (arr[t], x) = ((arr = log)[t] + Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    // The value reassigns the index of the target: result[t] gets the 5, result[t + 32] keeps its 0
    [GpuKernel]
    public static void IndexDeconstructionTargetKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (result[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, 0), 1);
        result[t] += x - 1;
    }

    [GpuKernel]
    public static void IndexDeconstructionTargetWithMaskKernel(int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (result[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, 0), 1);
        result[t] += x - 1;
    }

    // The split is in the index of a later target, which also writes the index of the first one: a[t] gets the 1
    // (the old i), b[0] gets the 2 (every lane reads lane 0), and i ends as t + 1
    [GpuKernel]
    public static void LaterTargetSplitKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (a[i], b[Warp.ShuffleSync(Full, i++, 0)]) = (1, 2);
        result[t] = i;
    }

    [GpuKernel]
    public static void LaterTargetSplitWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (a[i], b[Warp.ShuffleSync(Full, i++, 0)]) = (1, 2);
        result[t] = i;
    }

    // Targets that are locals: nothing to evaluate before the value, so the order cannot show
    [GpuKernel]
    public static void LocalTargetsKernel(int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        (x, y) = (Warp.ShuffleSync(Full, t, t), 2);
        result[t] = x * 10 + y;
    }
}
