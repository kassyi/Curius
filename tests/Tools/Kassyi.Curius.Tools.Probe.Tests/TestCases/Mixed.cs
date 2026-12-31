#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

static string Run(Action<int[]> launch) { int[] r = new int[4]; launch(r); return Probe.Text(r); }
Probe.Add("Next", () => Run(r => K.LaunchNext(r, blockDimX: 4)));
Probe.Add("Last", () => Run(r => K.LaunchLast(r, blockDimX: 4)));
Probe.Add("Mask", () => Run(r => K.LaunchMask(r, blockDimX: 4)));
Probe.Add("Unknown", () => Run(r => K.LaunchUnknown(r, blockDimX: 4)));
Probe.Check("ByHand", () =>
{
    int[] r = new int[4];
    K.LaunchByHand(r, blockDimX: 4);
    return Probe.Compare(r, static i => i * 2);
});

public static partial class K
{
    [GpuDeviceFunction]
    private static int Twice(int value) => value * 2;

    [GpuKernel]
    public static void Next(int[] r)
    {
        int t = ThreadIndex.X;
        r[t] = t;
        Gpu.SyncThreads();
        int next = r[(t + 1) % 4];
        Gpu.SyncThreads();
        r[t] = next;
    }

    // Without a barrier, the last thread that writes wins
    [GpuKernel]
    public static void Last(int[] r) { r[0] = ThreadIndex.X; }

    [GpuKernel]
    public static void Mask(int[] r) { r[ThreadIndex.X] = (int)Warp.ActiveMask(); }

    [GpuKernel]
    public static void Unknown(int[] r) { r[ThreadIndex.X] = Warp.ReduceAddSync(15u, 1); }

    [GpuKernel]
    public static void ByHand(int[] r) { r[ThreadIndex.X] = Twice(ThreadIndex.X); }
}
