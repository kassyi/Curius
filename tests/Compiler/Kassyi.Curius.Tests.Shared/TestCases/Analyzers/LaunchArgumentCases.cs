using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace LaunchCases;

public static partial class Kernels
{
    [GpuKernel]
    public static void Fill(int[] data)
    {
        data[ThreadIndex.X] = 1;
    }
}

public static partial class Imported
{
    [CudaImport("k.fatbin")]
    public static partial void Scale([In] float[] data, uint gridDimX, uint blockDimZ);
}

public static class OutOfRange
{
    private const uint Wide = 2048;

    public static void BlockDimX(int[] data)
    {
        Kernels.LaunchFill(data, blockDimX: 2048);
    }

    public static void BlockDimZ(int[] data)
    {
        Kernels.LaunchFill(data, blockDimX: 32, blockDimZ: 66);
    }

    public static void GridDimY(int[] data)
    {
        Kernels.LaunchFill(data, gridDimY: 70000);
    }

    public static void ZeroGridDimX(int[] data)
    {
        Kernels.LaunchFill(data, gridDimX: 0);
    }

    public static void BlockProduct(int[] data)
    {
        Kernels.LaunchFill(data, blockDimX: 64, blockDimY: 32);
    }

    public static void BlockProductWithRuntimeAxis(int[] data, uint z)
    {
        Kernels.LaunchFill(data, blockDimX: 1024, blockDimY: 2, blockDimZ: z);
    }

    public static void UintMaxGridDimX(int[] data)
    {
        Kernels.LaunchFill(data, gridDimX: uint.MaxValue);
    }

    public static void GridDimXOneAboveLimit(int[] data)
    {
        Kernels.LaunchFill(data, gridDimX: 2147483648u);
    }

    public static void UncheckedMinusOne(int[] data)
    {
        Kernels.LaunchFill(data, gridDimX: unchecked((uint)-1));
    }

    public static void ConstField(int[] data)
    {
        Kernels.LaunchFill(data, blockDimX: Wide);
    }

    public static void NamedOutOfOrder(int[] data)
    {
        Kernels.LaunchFill(data, blockDimZ: 1, blockDimX: 2049, gridDimX: 1);
    }

    public static void PointerLauncher()
    {
        Kernels.LaunchFillPtr(default, blockDimX: 4096);
    }

    public static void ImportedLauncher(float[] data)
    {
        Imported.Scale(data, gridDimX: 1, blockDimZ: 67);
    }
}

public static class Accepted
{
    public static void Limits(int[] data)
    {
        Kernels.LaunchFill(data, gridDimX: 2147483647, gridDimY: 65535, gridDimZ: 65535, blockDimX: 1024);
        Kernels.LaunchFill(data, gridDimX: 1, blockDimX: 1, blockDimY: 1, blockDimZ: 64);
        Kernels.LaunchFill(data, blockDimX: 32, blockDimY: 32);
        Kernels.LaunchFill(data, blockDimX: 16, blockDimY: 16, blockDimZ: 4);
    }

    public static void NotConstants(int[] data, uint n)
    {
        Kernels.LaunchFill(data, gridDimX: n, blockDimX: n, blockDimY: n);
    }

    public static void Omitted(int[] data)
    {
        Kernels.LaunchFill(data);
    }

    public static void ImportedLauncher(float[] data)
    {
        Imported.Scale(data, gridDimX: 1, blockDimZ: 64);
    }
}
