using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Layout;

// Eight-byte aligned, passed to functions by in
public struct InWide
{
    public long High;
    public int Low;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct InPacked
{
    public byte Tag;
    public int Value;
    public InWide Wide;
}

public static partial class UnalignedInArgumentKernels
{
    [GpuDeviceFunction]
    public static int Twice(in int value) => value * 2;

    [GpuDeviceFunction]
    public static int Sum(in InWide wide, in int value) => (int)wide.High + wide.Low * 10 + value * 100;

    [GpuKernel]
    public static void InArgumentKernel(InPacked[] data, int[] result)
    {
        int t = ThreadIndex.X;
        int n = data.Length;
        result[t] = Twice(in data[t].Value);
        result[n + t] = Twice(data[t].Value);
        result[2 * n + t] = Sum(in data[t].Wide, data[t].Value);
    }

    // The same arguments in a body that the CPU paths split
    [GpuKernel]
    public static void InArgumentAcrossABarrierKernel(InPacked[] data, int[] result)
    {
        int t = ThreadIndex.X;
        int n = data.Length;
        data[t].Value += 1;
        Gpu.SyncThreads();
        int next = (t + 1) % n;
        result[t] = Twice(in data[next].Value) + Sum(data[next].Wide, in data[next].Value);
    }
}
