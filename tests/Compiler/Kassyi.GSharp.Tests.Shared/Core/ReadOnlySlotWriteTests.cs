using System;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// A write through a <c>[GpuReadOnly]</c> slot that holds a writable array reaches that array on every path. The slot
/// has const elements on the device; the prelude removes the const where an element is a location, so the generated
/// code builds (GSH0118 does not report these writes, because the promise is about the array the host passed).
/// </summary>
[Category(TestCategory.Syntax)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public class ReadOnlySlotWriteTests : TranspilerTestBase
{
    private static readonly uint[] ReadOnlyValues = [100u, 200u, 300u, 400u, 500u, 600u];

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignedParameter_WriteGoesToWritable_WritesTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = new uint[6];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchReassignedParameterKernel(r, o));

        Assert.Equal([15u, 0u, 0u, 0u, 0u, 0u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void VarLocalFromReadOnly_ReassignedWritable_WritesTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = new uint[6];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchVarLocalFromReadOnlyKernel(r, o));

        Assert.Equal([1u, 0u, 0u, 0u, 0u, 0u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ParameterStructReadOnlyField_GivenWritable_WritesTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = new uint[6];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchParameterStructReadOnlyFieldKernel(Holder(r), o));

        Assert.Equal([1u, 0u, 0u, 0u, 0u, 0u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void CopiedStructReadOnlyField_GivenWritable_IncrementsTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = new uint[6];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchCopiedStructReadOnlyFieldKernel(Holder(r), o));

        Assert.Equal([1u, 0u, 0u, 0u, 0u, 0u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignedParameter_EveryIndexTypeAndCompound_WriteTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = [0u, 0u, 0u, 0u, 10u, 20u];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchIndexTypesAndCompoundKernel(r, o));

        Assert.Equal([1u, 2u, 3u, 4u, 15u, 19u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignedParameter_SpanFill_WritesTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = new uint[6];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchSpanFillKernel(r, o));

        Assert.Equal([7u, 7u, 7u, 7u, 7u, 7u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignedParameter_SpanReverseAndClear_WriteTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = [1u, 2u, 3u, 4u, 5u, 6u];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchSpanReverseClearKernel(r, o));

        Assert.Equal([6u, 5u, 4u, 3u, 0u, 0u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignedParameter_RefArgument_WritesTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = [41u, 0u, 0u, 0u, 0u, 0u];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchRefArgumentKernel(r, o));

        Assert.Equal([42u, 0u, 0u, 0u, 0u, 0u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignedParameter_RefLocalElement_WritesTheWritable(bool forceManaged)
    {
        uint[] r = [..ReadOnlyValues];
        uint[] o = new uint[6];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchRefLocalElementKernel(r, o));

        Assert.Equal([0u, 3u, 0u, 0u, 0u, 0u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    private static ReadOnlySlotHolder Holder(uint[] readOnly) => new() { Fixed = readOnly, Free = [] };

    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
