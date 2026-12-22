using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// A <c>readonly Memory</c> field of a <c>ref</c> struct: the launcher compiles, a write through the view reaches the
/// caller, and a kernel that assigns the whole struct changes the field, as C# does.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ReadonlyViewFieldTests
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughReadonlyMemoryField_StructKept_CallerSeesTheWriteAndKeepsTheView()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] items = [1, 2];
        var bag = new ReadonlyViewBag(items);

        ReadonlyViewFieldKernels.LaunchWriteKernel(ref bag, blockDimX: 1);

        Assert.Equal([5, 2], items);
        Assert.Equal(2, bag.Items.Length);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughReadonlyMemoryField_StructSetToDefault_CallerSeesTheWriteAndHoldsDefault()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] items = [1, 2];
        var bag = new ReadonlyViewBag(items);

        ReadonlyViewFieldKernels.LaunchWriteThenClearKernel(ref bag, blockDimX: 1);

        Assert.Equal([5, 2], items);
        Assert.True(bag.Items.IsEmpty);
    }
}
