#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryRefFormsKernels"/> on CUDA and on both CPU paths (#2406, #2123): an element written
/// through an <c>in</c> or <c>ref readonly</c> <c>SharedMemory&lt;T&gt;</c> reaches the caller's memory, and a local
/// that is passed by <c>ref</c>, assigned again or aliased by a <c>ref</c> local holds the memory it was given.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryRefFormsTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void InParameter_ElementWrite_WritesTheCallersMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchInElementWriteKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void InParameter_DynamicCount_ElementWrite_WritesTheCallersMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged,
            () => SharedMemoryRefFormsKernels.LaunchInElementWriteDynamicKernel(output, 8, blockDimX: 8,
                sharedMemBytes: 8 * sizeof(int)));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void InParameter_ArgumentWithoutInKeyword_WritesTheCallersMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchInWithoutKeywordKernel(output, blockDimX: 8));

        Assert.Equal([11, 12, 13, 14, 15, 16, 17, 18], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void InParameter_CreationArgument_WritesTheTemporaryMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchInCreationArgumentKernel(output, blockDimX: 8));

        Assert.Equal([51, 52, 53, 54, 55, 56, 57, 58], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void InParameter_LocalAcrossBarrier_WritesTheCallersMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchInFrameLocalKernel(output, blockDimX: 8));

        Assert.Equal([41, 42, 43, 44, 45, 46, 47, 48], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefReadOnlyReturn_ElementWrite_WritesTheCallersMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged,
            () => SharedMemoryRefFormsKernels.LaunchRefReadOnlyReturnElementWriteKernel(output, blockDimX: 8));

        Assert.Equal([61, 62, 63, 64, 65, 66, 67, 68], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefReadOnlyParameter_ElementWrite_WritesTheCallersMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchRefReadOnlyElementWriteKernel(output, blockDimX: 8));

        Assert.Equal([21, 22, 23, 24, 25, 26, 27, 28], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void InAndRefOfOneLocal_RefAssignment_InSeesTheNewMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchInAndRefOfOneLocalKernel(output, blockDimX: 8));

        Assert.Equal([7, 7, 7, 7, 7, 7, 7, 7], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefParameter_StaticLocal_CalleeReassigns_LocalIsTheOther(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchStaticLocalRefKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefParameter_DynamicLocal_CalleeReassigns_LocalIsTheOther(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged,
            () => SharedMemoryRefFormsKernels.LaunchDynamicLocalRefKernel(output, 8, blockDimX: 8,
                sharedMemBytes: 2 * 8 * sizeof(int)));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false, 1, new[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    [InlineData(true, 1, new[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    [InlineData(false, 0, new[] { 100, 101, 102, 103, 104, 105, 106, 107 })]
    [InlineData(true, 0, new[] { 100, 101, 102, 103, 104, 105, 106, 107 })]
    public void StaticLocal_Reassigned_UsesTheOtherMemory(bool forceManaged, int pick, int[] expected)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged,
            () => SharedMemoryRefFormsKernels.LaunchStaticLocalReassignedKernel(output, pick, blockDimX: 8));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void StaticLocal_RefLocal_WritesThroughTheRef(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchStaticLocalRefLocalKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_RefLocal_AssignsTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefLocalKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_RefArgument_AssignsTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefArgumentKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_ParenthesizedRefArgument_AssignsTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefParenthesizedArgumentKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_ParenthesizedRefLocal_AssignsTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefParenthesizedLocalKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_SequencedRefArgument_AssignsTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefSequencedArgumentKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_RefReturn_AssignsTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefReturnKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_InHolderElementWrite_WritesTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchInHolderFieldElementWriteKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_InHolderCopiedByValue_WritesTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchInHolderFieldCopyKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_RefReadOnlyReturn_ElementWrite_WritesTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefReadOnlyReturnElementWriteKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_RefProperty_AssignsTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefPropertyKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_RefReturnedByLocalFunction_RebindsAndWritesTheField(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryRefFormsKernels.LaunchFieldRefLocalFunctionKernel(output, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], output);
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
