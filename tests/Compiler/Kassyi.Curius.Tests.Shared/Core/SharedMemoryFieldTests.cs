#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryFieldKernels"/> on CUDA and on both CPU paths (#2163): a ref struct with a
/// <c>SharedMemory&lt;T&gt;</c> field is built, and its field holds the memory it was given.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryFieldTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_NoBarrier_ReadsWhatItWrote(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldWriteReadKernel(data, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_AssignedFromLocal_SharesTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldFromLocalKernel(data, blockDimX: 8));

        Assert.Equal([5, 6, 7, 8, 9, 10, 11, 12], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_PassedByRef_CalleeWritesElement(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldPassedByRefKernel(data, blockDimX: 8));

        Assert.Equal([10, 11, 12, 13, 14, 15, 16, 17], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_PassedByIn_CalleeWritesElement(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldPassedByInKernel(data, blockDimX: 8));

        Assert.Equal([20, 21, 22, 23, 24, 25, 26, 27], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyField_ElementWrite_CompilesAndRuns(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged,
            () => SharedMemoryFieldKernels.LaunchReadOnlyFieldElementWriteKernel(data, 0, blockDimX: 8));

        Assert.Equal([30, 31, 32, 33, 34, 35, 36, 37], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructComputedProperty_ReturnsAndAcceptsTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchPropertyWriteReadKernel(data, blockDimX: 8));

        Assert.Equal([50, 51, 52, 53, 54, 55, 56, 57], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalFunctionReturningSharedMemoryByRef_AssignsTheCallerLocal(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchLocalFunctionRefReturnKernel(data, blockDimX: 8));

        Assert.Equal([90, 91, 92, 93, 94, 95, 96, 97], data);
    }

    // mutant: TryGetPointedAtType does not look into SharedMemory<T> (const int** takes no int**)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ForRefLocals_OfSharedMemory_ReadAndWriteTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchForRefLocalsKernel(data, blockDimX: 8));

        Assert.Equal([0, 11, 22, 33, 44, 55, 66, 77], data);
    }

    // mutant: StructOrdering does not look into SharedMemory<T> (the C++ names the item before its definition)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_MemoryOfAUserStruct_HoldsItsFields(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchUserStructFieldKernel(data, blockDimX: 8));

        Assert.Equal([120, 122, 124, 126, 128, 130, 132, 134], data);
    }

    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
