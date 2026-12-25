using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.StateMachines;

// Warp collectives that the CPU stack models can and cannot key by the passes of the loops around them
public static class StackUnkeyedCollectiveCases
{
    [GpuDeviceFunction]
    public static int Exchange(int v) => Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);

    [GpuDeviceFunction]
    public static IEnumerable<int> Three()
    {
        yield return 0;
        yield return 1;
        yield return 2;
    }

    // The loop is counted at the start of the body, which every element runs
    [GpuKernel]
    public static void ForEachOverIteratorKernel(int[] r)
    {
        int v = ThreadIndex.X;
        foreach (int k in Three())
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        }

        r[ThreadIndex.X] = v;
    }

    // The macro stays a lambda, as its body holds no collective of its own
    [GpuKernel]
    public static void CallInGridStrideLoopKernel(int[] r)
    {
        int v = ThreadIndex.X;
        Gpu.GridStrideLoop(64, i => { v = Exchange(v * 3 + i / 32); });
        r[ThreadIndex.X] = v;
    }

    [GpuKernel]
    public static void LocalFunctionInLoopKernel(int[] r)
    {
        int v = ThreadIndex.X;
        for (int k = 0; k < 3; k++)
        {
            v = Step(v * 3 + k);
        }

        r[ThreadIndex.X] = v;

        static int Step(int x) => Warp.ShuffleXorSync(0xFFFFFFFFu, x, 1);
    }

    // No loop repeats the call
    [GpuKernel]
    public static void LocalFunctionWithoutLoopKernel(int[] r)
    {
        r[ThreadIndex.X] = Step(ThreadIndex.X);

        static int Step(int x) => Warp.ShuffleXorSync(0xFFFFFFFFu, x, 1);
    }
}
