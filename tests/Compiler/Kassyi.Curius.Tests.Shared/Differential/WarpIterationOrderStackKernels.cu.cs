using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS
using System;
#endif

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels with a warp shuffle in a loop whose statement changes the loop variable before the shuffle reads it (#2131):
/// the stack models add the pass counters of the loop to the body and keep the order of C#. The state machine reports
/// most of these forms, so the kernels are built only with both CPU paths on stacks.
/// </summary>
[SkipSnapshotConsistency("Built only with both CPU paths on stacks, where the state machine would reject it")]
public static unsafe partial class WarpIterationOrderStackKernels
{
#if CURIUS_BOTH_STACKS
    private const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static void AddTo(ref int target, int value)
    {
        target += value;
    }

    [GpuKernel]
    public static void PointerCompoundTargetKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* p = stackalloc int[4];
        int k = 0;
        while (k < 4)
        {
            p[k] = t + k;
            p[k++] ^= Warp.ShuffleXorSync(Full, (t * 5) + k, 1);
        }

        output[t] = p[0] + (p[1] * 100) + (p[2] * 10000) + (p[3] * 1000000);
    }

    [GpuKernel]
    public static void SpanCompoundTargetKernel(int[] output)
    {
        int t = ThreadIndex.X;
        Span<int> s = stackalloc int[4];
        int k = 0;
        while (k < 4)
        {
            s[k] = t + k;
            s[k++] ^= Warp.ShuffleXorSync(Full, (t * 5) + k, 1);
        }

        output[t] = s[0] + (s[1] * 100) + (s[2] * 10000) + (s[3] * 1000000);
    }

    [GpuKernel]
    public static void ArrayTargetKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int k = 0;
        do
        {
            output[t + (32 * k++)] = Warp.ShuffleXorSync(Full, (t * 5) + k, 1);
        } while (k < 4);
    }

    [GpuKernel]
    public static void LeftOperandKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int k = 0; k < 4;)
        {
            v = (v * 3) + (k++ ^ Warp.ShuffleXorSync(Full, (t * 5) + k, 1));
        }

        output[t] = v;
    }

    [GpuKernel]
    public static void RefArgumentKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* p = stackalloc int[4];
        int k = 0;
        while (k < 4)
        {
            p[k] = t + k;
            AddTo(ref p[k++], Warp.ShuffleXorSync(Full, (t * 5) + k, 1));
        }

        output[t] = p[0] + (p[1] * 100) + (p[2] * 10000) + (p[3] * 1000000);
    }

    [GpuKernel]
    public static void SwitchArmKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        while (k < 4)
        {
            v = (v * 3) + ((k++ & 1) switch { 0 => Warp.ShuffleXorSync(Full, (t * 5) + k, 1), _ => k });
        }

        output[t] = v;
    }

    // Lane 1 passes 2 in the first pass and exits after the loop; lane 0 passes 3 in the second pass. The passes of a call in a
    // local function are not known, so the CPU paths leave out the check of the lanes that have exited, and lane 0 goes on
    // without lane 1. Lanes in different passes have no value on the GPU yet, so only the CPU paths run it
    [GpuKernel]
    public static void LanesPassMasksInLocalFunctionInDifferentPassesKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        int Reduce(uint mask, int value) => Warp.ReduceAddSync(mask, value);
        if (t < 2)
        {
            for (int k = 0; k < 2; k++)
            {
                if (k == 1 - t)
                {
                    v = Reduce(t == 0 ? 3u : 2u, t + 1);
                }
            }
        }

        output[t] = v;
    }
#endif
}
