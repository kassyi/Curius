using Kassyi.Curius.Core;

// Shared memory created in field initializers, which run in the constructor of the struct that the kernel calls
public struct SharedInFieldInitializer
{
    public int X = new SharedMemory<int>(16)[0];

    public SharedInFieldInitializer() { }
}

public ref struct SharedFieldInRefStruct
{
    public SharedMemory<int> S = new SharedMemory<int>(16);

    public SharedFieldInRefStruct() { }
}

public static partial class StaticSharedFieldInitializerCases
{
    [GpuKernel]
    public static void PlainStruct(int[] data)
    {
        var holder = new SharedInFieldInitializer();
        data[0] = holder.X;
    }

    [GpuKernel]
    public static void RefStruct(int[] data)
    {
        var holder = new SharedFieldInRefStruct();
        data[0] = holder.S[0];
    }
}
