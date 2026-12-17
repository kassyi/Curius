#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

// The user's part of the classes of NestedManagedLaunchKernels.cu.cs: their static constructors launch kernels. Each
// runs when the first GPU thread of a launch reaches the class, which is why a launch is under way on the thread

public static partial class NestedSameClassKernels
{
    public const int Count = 4;

    public static readonly int[] FromInitializer = LaunchFromInitializer();

    private static int[] LaunchFromInitializer()
    {
        var values = new int[Count];
        LaunchCountKernel(values, blockDimX: Count);
        return values;
    }
}

public static partial class NestedLaunchingHelper
{
    public static readonly int[] InnerValues = new int[24];

    static NestedLaunchingHelper()
    {
        // A static constructor on a worker of the stack launcher does not see the execution of the test
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedInnerKernels.LaunchRotateKernel(InnerValues, gridDimX: 3, blockDimX: 8);
        }
    }
}

public static partial class NestedThrowingHelper
{
    public static Exception? Caught;

    static NestedThrowingHelper()
    {
        try
        {
            using (GpuExecution.Use(KernelExecution.Managed))
            {
                NestedInnerKernels.LaunchDivideKernel(new int[8], 0, blockDimX: 8);
            }
        }
        catch (DivideByZeroException failure)
        {
            Caught = failure;
        }
    }
}

public static partial class NestedSaltHelper
{
    public static readonly int[] InnerValues = new int[8];

    static NestedSaltHelper()
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedInnerKernels.LaunchRotateKernel(InnerValues, gridDimX: 1, blockDimX: 8);
        }
    }
}

public static partial class NestedFailingGridHelper
{
    public static Exception? Caught;

    static NestedFailingGridHelper()
    {
        try
        {
            ManagedGpuContext.InitializeGrid(-1);
        }
        catch (ArgumentOutOfRangeException failure)
        {
            Caught = failure;
        }
    }
}

public static partial class NestedMaskHelper
{
    public static readonly uint[] Masks = new uint[8];

    static NestedMaskHelper()
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedInnerKernels.LaunchActiveMaskKernel(Masks, blockDimX: 8);
        }
    }
}
