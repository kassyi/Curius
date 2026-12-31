const int Threads = 4;
Probe.Add("Add", () => { int[] r = new int[4]; K.LaunchAdd(r, blockDimX: Threads); return Probe.Text(r); });
Probe.Add("Max", () => { int[] r = new int[4]; K.LaunchMax(r, blockDimX: Threads); return Probe.Text(r); });

public static partial class K
{
    [GpuKernel]
    public static void Add(int[] r) { r[ThreadIndex.X] = 1; }

    [GpuKernel]
    public static void Max(int[] r) { r[ThreadIndex.X] = Math.Max(ThreadIndex.X, 2); }
}
