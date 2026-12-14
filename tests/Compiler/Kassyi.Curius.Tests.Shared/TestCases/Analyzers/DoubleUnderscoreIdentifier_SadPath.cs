using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

public struct CURI_57_ReservedFieldStruct
{
    public int __curius_value;
}

public static partial class CURI_57_DoubleUnderscoreIdentifier_SadPath
{
    [GpuKernel]
    public static void LocalKernel(int[] data)
    {
        int __curius_state = data[ThreadIndex.X];
        data[ThreadIndex.X] = __curius_state;
    }

    [GpuKernel]
    public static void ParameterKernel(int[] a__b)
    {
        a__b[ThreadIndex.X] = 0;
    }

    [GpuKernel]
    public static void PatternKernel(int[] data)
    {
        if (data[ThreadIndex.X] is int __tmp)
        {
            data[ThreadIndex.X] = __tmp;
        }
    }

    [GpuDeviceFunction]
    public static int __Helper(int x) => x;

    [GpuKernel]
    public static void StructFieldKernel(CURI_57_ReservedFieldStruct[] items)
    {
        items[ThreadIndex.X].__curius_value = 1;
    }
}
