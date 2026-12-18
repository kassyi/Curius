using Kassyi.Curius.Core;

public static partial class StaticSharedCases
{
    [GpuDeviceFunction]
    public static void Shared32K(float[] data)
    {
        var s = new SharedMemory<float>(8192);
        s[0] = data[0];
    }

    [GpuDeviceFunction]
    public static void Shared16K(float[] data)
    {
        var s = new SharedMemory<float>(4096);
        s[0] = data[0];
    }

    [GpuDeviceFunction]
    public static void Shared40KInside(float[] data)
    {
        var s = new SharedMemory<float>(10240);
        s[0] = data[0];
    }

    [GpuDeviceFunction]
    public static void CallsShared40K(float[] data)
    {
        Shared40KInside(data);
    }

    [GpuDeviceFunction]
    public static void Shared30K(float[] data)
    {
        var s = new SharedMemory<float>(7680);
        s[0] = data[0];
    }

    [GpuDeviceFunction]
    public static void Shared64KNotCalled(float[] data)
    {
        var s = new SharedMemory<float>(16384);
        s[0] = data[0];
    }

    [GpuDeviceFunction]
    public static void GenericShared<T>(T[] data) where T : unmanaged
    {
        var s = new SharedMemory<T>(8192);
        s[0] = data[0];
    }

    [GpuDeviceFunction]
    public static void GridBarrier(float[] data)
    {
        Gpu.SyncGrid();
        data[0] = 0f;
    }

    [GpuKernel]
    public static void TwoDeclarationsAbove48K(float[] data)
    {
        var a = new SharedMemory<float>(8192);
        var b = new SharedMemory<float>(8192);
        a[0] = data[0];
        b[0] = a[0];
    }

    [GpuKernel]
    public static void DeclarationInCalledFunction(float[] data)
    {
        var a = new SharedMemory<float>(8192);
        a[0] = data[0];
        Shared32K(data);
    }

    [GpuKernel]
    public static void TwoLevelsOfFunctions(float[] data)
    {
        var a = new SharedMemory<float>(4096);
        a[0] = data[0];
        CallsShared40K(data);
    }

    [GpuKernel(AllowOversizedSharedMemory = true)]
    public static void OversizedStillReports(float[] data)
    {
        var a = new SharedMemory<float>(8192);
        var b = new SharedMemory<float>(8192);
        a[0] = data[0];
        b[0] = a[0];
    }

    [GpuKernel]
    public static void JustFitsWithEpoch(float[] data)
    {
        var a = new SharedMemory<float>(12287);
        a[0] = data[0];
    }

    [GpuKernel]
    public static void ExactlyFortyEightK(float[] data)
    {
        var a = new SharedMemory<float>(12288);
        a[0] = data[0];
    }

    [GpuKernel]
    public static void SameFunctionCalledTwice(float[] data)
    {
        Shared30K(data);
        Shared30K(data);
    }

    [GpuKernel]
    public static void DeclarationInLoop(float[] data)
    {
        for (var i = 0; i < 4; i++)
        {
            var s = new SharedMemory<float>(7680);
            s[0] = data[i];
        }
    }

    [GpuKernel]
    public static void TwoInstantiationsOfAGenericFunction(float[] floats, double[] doubles)
    {
        GenericShared(floats);
        GenericShared(doubles);
    }

    [GpuKernel]
    public static void DynamicCount(float[] data, int count)
    {
        var s = new SharedMemory<float>(count);
        s[0] = data[0];
    }

    [GpuKernel]
    public static void SmallFunctionCalled(float[] data)
    {
        Shared16K(data);
    }

    [GpuKernel(Cooperative = true)]
    public static void GridBarrierReservationFits(float[] data)
    {
        var a = new SharedMemory<float>(12286);
        a[0] = data[0];
        GridBarrier(data);
    }

    [GpuKernel(Cooperative = true)]
    public static void GridBarrierReservationOverflows(float[] data)
    {
        var a = new SharedMemory<float>(12287);
        a[0] = data[0];
        GridBarrier(data);
    }

    [GpuKernel]
    public static void GenericKernelWithUnresolvedElement<T>(T[] data) where T : unmanaged
    {
        var s = new SharedMemory<T>(16384);
        s[0] = data[0];
    }

    [GpuKernel]
    public static void ZeroCount(float[] data)
    {
        var s = new SharedMemory<float>(0);
        data[0] = 0f;
    }
}
