using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

public struct CURI_57_PlainStruct
{
    public int Value;
}

// Only used from host code, so its C++-reserved field names are never emitted.
public struct CURI_57_HostOnlyStruct
{
    public int register;
    public int __curius_value;
}

public static partial class CURI_57_CppReservedIdentifier_HappyPath
{
    [GpuKernel]
    public static void OrdinaryNamesKernel(int[] data, CURI_57_PlainStruct[] items)
    {
        int value = data[ThreadIndex.X];
        int @value2 = value + items[ThreadIndex.X].Value;
        int _single = @value2;
        int snake_case = _single;
        data[ThreadIndex.X] = snake_case;
    }

    public static int HostOnly(CURI_57_HostOnlyStruct s) => s.register + s.__curius_value;
}
