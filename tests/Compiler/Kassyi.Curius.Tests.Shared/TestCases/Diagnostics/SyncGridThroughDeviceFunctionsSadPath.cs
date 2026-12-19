using System;
using Kassyi.Curius.Core;

public struct GridGuard : IDisposable
{
    public void Dispose() { Gpu.SyncGrid(); }
}

public struct GridStepper
{
    public int Count;

    public void Step() { Gpu.SyncGrid(); }
}

public static partial class SyncGridReachCases
{
    [GpuDeviceFunction]
    public static void Barrier() { Gpu.SyncGrid(); }

    [GpuDeviceFunction]
    public static void One() { Barrier(); }

    [GpuDeviceFunction]
    public static void Two() { One(); }

    [GpuDeviceFunction]
    public static int Identity(int x)
    {
        Gpu.SyncGrid();
        return x;
    }

    [GpuDeviceFunction]
    public static void BlockOnly() { Gpu.SyncThreads(); }

    [GpuDeviceFunction]
    public static void Ping(int n)
    {
        if (n > 0)
        {
            Pong(n - 1);
        }
        else
        {
            Gpu.SyncGrid();
        }
    }

    [GpuDeviceFunction]
    public static void Pong(int n) { Ping(n); }

    [GpuKernel]
    public static void ThroughOneFunction(int[] data)
    {
        Barrier();
    }

    [GpuKernel]
    public static void ThroughTwoFunctions(int[] data)
    {
        Two();
    }

    [GpuKernel]
    public static void ThroughStructMethod(int[] data)
    {
        var stepper = new GridStepper();
        stepper.Step();
    }

    [GpuKernel]
    public static void ThroughDispose(int[] data)
    {
        using var guard = new GridGuard();
        data[0] = 1;
    }

    [GpuKernel]
    public static void TwoCallsOfOneFunction(int[] data)
    {
        Barrier();
        Barrier();
    }

    [GpuKernel]
    public static void NestedCalls(int[] data)
    {
        data[0] = Identity(Identity(1));
    }

    [GpuKernel]
    public static void MutualRecursion(int[] data)
    {
        Ping(3);
    }

    [GpuKernel]
    public static void InLocalFunction(int[] data)
    {
        void Local()
        {
            Barrier();
        }

        Local();
        Local();
    }

    [GpuKernel]
    public static void MethodGroupOnly(int[] data)
    {
        Action action = Barrier;
        data[0] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void CooperativeKernel(int[] data)
    {
        Barrier();
        data[0] = Identity(1);
    }

    [GpuKernel]
    public static void BlockBarrierOnly(int[] data)
    {
        BlockOnly();
    }
}
