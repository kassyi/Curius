#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Array-typed conditional expressions that hold a split (a warp shuffle or a call that suspends) in the branch not
/// taken for a uniform condition: the array they pick is used like any other array, so a null one is checked and
/// <c>.Length</c> is the length of the array.
/// </summary>
#pragma warning disable CS8602 // C#: NullReferenceException on a null array, which the tests check
[SkipSnapshotConsistency("Verified by ConditionalSplitArrayDifferentialTests on the managed, native and CUDA paths")]
public static partial class ConditionalSplitArrayDifferentialKernels
{
    [GpuDeviceFunction]
    public static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuKernel]
    public static void IndexKernel(int[]? a, int[] b, int c, int[] o)
    {
        o[ThreadIndex.X] = (c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a))[1];
    }

    [GpuKernel]
    public static void IndexStoreKernel(int[]? a, int[] b, int c, int[] o)
    {
        (c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a))[ThreadIndex.X] = ThreadIndex.X + 1;
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void LengthKernel(int[]? a, int[] b, int c, int[] o)
    {
        o[ThreadIndex.X] = (c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a)).Length;
    }

    [GpuKernel]
    public static void LengthCallKernel(int[]? a, int[] b, int c, int[] o)
    {
        o[ThreadIndex.X] = (c != 0 ? a : (Wait(c) == 0 ? b : a)).Length;
    }

    [GpuKernel]
    public static void ForEachKernel(int[]? a, int[] b, int c, int[] o)
    {
        int sum = 0;
        foreach (int v in c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a))
        {
            sum += v;
        }

        o[ThreadIndex.X] = sum;
    }

    [GpuKernel]
    public static void NullCondLenKernel(int[]? a, int[] b, int c, int[] o)
    {
        o[ThreadIndex.X] = (c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a))?.Length ?? -1;
    }

    [GpuKernel]
    public static void ForLoopLengthKernel(int[]? a, int[] b, int c, int[] o)
    {
        int sum = 0;
        for (int i = 0; i < 2; i++)
        {
            sum += (c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a)).Length;
        }

        o[ThreadIndex.X] = sum;
    }

    [GpuKernel]
    public static void SwitchLengthKernel(int[]? a, int[] b, int c, int[] o)
    {
        switch (c)
        {
            case 0:
            case 1:
                o[ThreadIndex.X] = (c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a)).Length;
                break;
            default:
                o[ThreadIndex.X] = -2;
                break;
        }
    }

    [GpuKernel]
    public static void WhileLengthKernel(int[]? a, int[] b, int c, int[] o)
    {
        int sum = 0;
        int i = 0;
        while (i < 2)
        {
            sum += (c != 0 ? a : (Warp.ShuffleSync(0xFFFFFFFFu, c, 0) == 0 ? b : a)).Length;
            i++;
        }

        o[ThreadIndex.X] = sum;
    }
}
