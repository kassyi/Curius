using Kassyi.Curius.Core;

namespace InterceptedCallCases;

public static partial class Calls
{
    [GpuDeviceFunction]
    public static int Add(int a, int b) => a + b;

    [GpuDeviceFunction]
    public static int Twice(int a) => a * 2;

    [GpuDeviceFunction]
    public static int FromDeviceFunction(int x) => Add(x, 1);

    public static int FromHost() => Add(3, 4);

    [GpuKernel]
    public static void InterceptedKernel(int[] result)
    {
        result[ThreadIndex.X] = Add(1, 2) + FromDeviceFunction(2);
    }

    [GpuKernel]
    public static void PlainKernel(int[] result)
    {
        result[ThreadIndex.X] = Twice(4);
    }
}
