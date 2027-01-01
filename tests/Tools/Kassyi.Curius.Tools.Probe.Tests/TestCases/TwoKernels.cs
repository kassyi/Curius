Probe.Add("Both", () => { K.LaunchFirst(1); K.LaunchSecond(1); return ""; });

public static partial class K
{
    [GpuKernel]
    public static void First(int n) { }

    [GpuKernel]
    public static void Second(int n) { }
}
