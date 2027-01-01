int[] shared = new int[4];
Probe.Add("First", () => { K.LaunchFirst(shared, blockDimX: 4); return Probe.Text(shared); });

public static partial class K
{
    [GpuKernel]
    public static void First(int[] r) { r[ThreadIndex.X]++; }
}
