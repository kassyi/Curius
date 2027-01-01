#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

static string Run(Action<int[]> launch) { int[] r = new int[4]; launch(r); return Probe.Text(r); }
Probe.Add("Next", () => Run(r => K.LaunchNext(r, blockDimX: 4)));
Probe.Add("Last", () => Run(r => K.LaunchLast(r, blockDimX: 4)));
Probe.Add("Mask", () => Run(r => K.LaunchMask(r, blockDimX: 4)));
Probe.Add("Unknown", () => Run(r => K.LaunchUnknown(r, blockDimX: 4)));
Probe.Add("Dies", () => { Environment.FailFast("the C# run ends here"); return Run(r => K.LaunchDies(r, blockDimX: 4)); });
Probe.Add("Unsigned", () => { uint threads = 4; return Run(r => K.LaunchUnsigned(r, blockDimX: threads)); });
Probe.Add("Idle", () => { Action<int[]> run = r => K.LaunchIdle(r, blockDimX: 4); return run.Method.Name.Length > 0 ? "0" : "1"; });
Probe.Add("NoText", () => { P[] r = new P[4]; K.LaunchNoText(r, blockDimX: 4); return Probe.Text(r); });
Probe.Add("Named", () => nameof(K.LaunchNamed) + ":" + Run(r => K.LaunchNamed(r, blockDimX: 4)));
Probe.Check("ByHand", () =>
{
    int[] r = new int[4];
    K.LaunchByHand(r, blockDimX: 4);
    return Probe.Compare(r, static i => i * 2);
});


public struct P { public int A; }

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
    public static void Dies(int[] r) { r[ThreadIndex.X] = 1; }

    [GpuKernel]
    public static void Unsigned(int[] r) { r[ThreadIndex.X] = 1; }

    [GpuKernel]
    public static void Idle(int[] r) { r[ThreadIndex.X] = 1; }

    [GpuKernel]
    public static void NoText(P[] r) { r[ThreadIndex.X].A = 1; }

    [GpuKernel]
    public static void ByHand(int[] r) { r[ThreadIndex.X] = Twice(ThreadIndex.X); }

    [GpuKernel]
    public static void Named(int[] r) { r[ThreadIndex.X] = 1; }
}
