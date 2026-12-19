using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

public struct CURI_58_ReservedFieldStruct
{
    public int register;
}

public struct CURI_58_OuterStruct
{
    public CURI_58_ReservedFieldStruct Inner;
}

public static partial class CURI_58_CppKeywordIdentifier_HappyPath
{
    [GpuKernel]
    public static void LocalKernel(int[] data)
    {
        int register = data[ThreadIndex.X];
        data[ThreadIndex.X] = register;
    }

    [GpuKernel]
    public static void ParameterKernel(int[] template)
    {
        template[ThreadIndex.X] = 0;
    }

    [GpuKernel]
    public static void VerbatimKernel(int[] data)
    {
        int @class = data[ThreadIndex.X];
        data[ThreadIndex.X] = @class;
    }

    [GpuKernel]
    public static void ContextualKeywordKernel(int[] data)
    {
        int not = data[ThreadIndex.X];
        data[ThreadIndex.X] = not;
    }

    [GpuKernel]
    public static void OutVarKernel(int[] data)
    {
        GetValue(out var union);
        data[ThreadIndex.X] = union;
    }

    [GpuDeviceFunction]
    public static void GetValue(out int value)
    {
        value = 1;
    }

    [GpuKernel]
    public static void LocalFunctionKernel(int[] data)
    {
        int mutable(int x) => x + 1;
        data[ThreadIndex.X] = mutable(data[ThreadIndex.X]);
    }

    [GpuKernel]
    public static void LambdaParameterKernel(int[] data)
    {
        Gpu.ForUnroll(0, 2, typename => { data[typename] = 0; });
    }

    [GpuKernel]
    public static void ForEachKernel(int[] data)
    {
        foreach (int and in data)
        {
            data[0] = and;
        }
    }

    [GpuDeviceFunction]
    public static int friend(int x) => x;

    [GpuDeviceFunction]
    public static int @class(int x) => x;

    [GpuKernel]
    public static void template(int[] data)
    {
        data[ThreadIndex.X] = 0;
    }

    [GpuKernel]
    public static void StructFieldKernel(CURI_58_ReservedFieldStruct[] items)
    {
        items[ThreadIndex.X].register = 1;
    }

    [GpuKernel]
    public static void NestedStructFieldKernel(int[] data)
    {
        CURI_58_OuterStruct outer = default;
        data[ThreadIndex.X] = outer.Inner.register;
    }
}
