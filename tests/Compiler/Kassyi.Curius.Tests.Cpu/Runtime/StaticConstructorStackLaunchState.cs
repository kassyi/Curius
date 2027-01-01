#nullable enable
namespace Kassyi.Curius.Tests.Cpu.Runtime;

// The user's part of the classes of StaticConstructorStackLaunchKernels.cu.cs: each launches its kernel while the
// class is being initialized. The launch takes the execution that the test selects on its thread

public static partial class StackConstructorKernels
{
    public const int Count = 4;

    public static readonly int[] Values;

    static StackConstructorKernels()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        Values = values;
    }
}

public static partial class StackConstructorOneThreadKernels
{
    public static readonly int[] Values;

    static StackConstructorOneThreadKernels()
    {
        var values = new int[4];
        LaunchCountKernel(values, blockDimX: 1);
        Values = values;
    }
}

public static partial class HeldRefConstructorKernels
{
    public const int Count = 4;

    public static readonly int[] Values;

    static HeldRefConstructorKernels()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        Values = values;
    }
}

public static partial class HeldRefInitializerKernels
{
    public const int Count = 4;

    public static readonly int[] Values = LaunchFromInitializer();

    private static int[] LaunchFromInitializer()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        return values;
    }
}

public static partial class StackPropertyInitializerKernels
{
    public const int Count = 4;

    public static int[] Values { get; } = LaunchFromInitializer();

    private static int[] LaunchFromInitializer()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        return values;
    }
}

public static partial class OwnFunctionConstructorKernels
{
    public const int Count = 4;

    public static readonly int[] Values;

    static OwnFunctionConstructorKernels()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        Values = values;
    }
}

public static partial class OwnFunctionInitializerKernels
{
    public const int Count = 4;

    public static readonly int[] Values = LaunchFromInitializer();

    private static int[] LaunchFromInitializer()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        return values;
    }
}

public static partial class BlockFunctionConstructorKernels
{
    public const int Count = 4;

    public static readonly int[] Values;

    static BlockFunctionConstructorKernels()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        Values = values;
    }
}

public static partial class BlockWaitConstructorKernels
{
    public const int Count = 4;

    public static readonly int[] Values;

    static BlockWaitConstructorKernels()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        Values = values;
    }
}

public static partial class BlockFunctionInitializerKernels
{
    public const int Count = 4;

    public static readonly int[] Values = LaunchFromInitializer();

    private static int[] LaunchFromInitializer()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        return values;
    }
}

public static partial class BlockMacroConstructorKernels
{
    public const int Count = 4;

    public static readonly int[] Values;

    static BlockMacroConstructorKernels()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        Values = values;
    }
}
