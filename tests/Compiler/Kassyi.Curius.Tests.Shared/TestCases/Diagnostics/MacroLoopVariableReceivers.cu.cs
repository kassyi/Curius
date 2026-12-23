using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public static partial class LoopVariableExtensions
{
    [GpuDeviceFunction]
    public static void Inc(this ref int x) => x++;

    [GpuDeviceFunction]
    public static int Twice(this in int x) => x * 2;

    [GpuDeviceFunction]
    public static int Plus(this int x, int y) => x + y;

    extension(ref int x)
    {
        [GpuDeviceFunction]
        public void Step() => x += 2;
    }
}

// The loop variable as the receiver of an extension member, which has no ref or in keyword at the call
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class MacroLoopVariableReceiverKernels
{
    [GpuKernel]
    public static void RefReceiverKernel(int[] data)
    {
        Gpu.ForUnroll(0, 4, i =>
        {
            i.Inc();
            (i).Inc();
            LoopVariableExtensions.Inc(ref i);
            i.Step();
        });
        Gpu.GridStrideLoop(data.Length, i =>
        {
            i.Inc();
        });
    }

    [GpuKernel]
    public static void RefLocalKernel(int[] data)
    {
        Gpu.ForUnroll(0, 4, i =>
        {
            ref int r = ref i;
            data[0] += r;
        });
    }

    // A copy may be changed, and a receiver taken by in or by value is only read
    [GpuKernel]
    public static void AllowedReceiverKernel(int[] data)
    {
        Gpu.ForUnroll(0, 4, i =>
        {
            int local = i;
            local.Inc();
            data[i] += local + i.Twice() + i.Plus(1);
        });
    }
}
