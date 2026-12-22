using Kassyi.Curius.Core;

namespace IrCppCases;

// A kernel that is also a device function: planned as a function, it is a suspending device function
public static class StackPopulation
{
    [GpuKernel, GpuDeviceFunction] public static void Both(int n) { Gpu.SyncThreads(); }
}

// A kernel whose in parameter the stack route reads through a pointer
public static class KernelInput
{
    [GpuKernel]
    public static void Entry(in int r, int[] o) { int t = r; }
}
