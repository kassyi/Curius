#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// A <c>[GpuReadOnly]</c> promise is about the array the host passed, not about the slot (a struct member, a
/// parameter) that holds it. Each kernel assigns such a slot, which is valid C#: the generated code has to build, and
/// it gives the values C# gives on the CUDA build and on both CPU paths.
/// </summary>
/// <remarks>
/// <c>o</c> starts as <c>[3, 1, 4, 1, 5, 9, 2, 6]</c> and <c>r</c> as <c>[100, 200, ..., 800]</c>, so a write that
/// reaches the wrong array shows in the expected values.
/// </remarks>
[Category(TestCategory.Syntax)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public class ReadOnlySlotWriteTests : TranspilerTestBase
{
    private static readonly uint[] OutputValues = [3u, 1u, 4u, 1u, 5u, 9u, 2u, 6u];

    private static readonly uint[] ReadOnlyValues = [100u, 200u, 300u, 400u, 500u, 600u, 700u, 800u];

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyScalarMember_Assigned_KeepsTheNewValue(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignScalarMemberKernel(o, Scalar(3u)));

        Assert.Equal(Expected(7u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyNestedMember_Assigned_KeepsTheNewValue(bool forceManaged)
    {
        var o = Output();
        var s = new ReadOnlySlotNested { P = new ReadOnlySlotPlain { A = 1u, B = 2u } };

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignNestedMemberKernel(o, s));

        Assert.Equal(Expected(9u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyScalarMember_InObjectInitializer_KeepsTheNewValue(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchInitializeScalarMemberKernel(o));

        Assert.Equal(Expected(8u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyProperty_Assigned_KeepsTheNewValue(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignPropertyKernel(o, new ReadOnlySlotProperty { Scale = 2u }));

        Assert.Equal(Expected(7u), o);
    }

    // A struct with a const member has no copy assignment, so the assignment, the swap and the element copy would not build
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void StructWithReadOnlyMember_Assigned_CopiesEveryMember(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignStructKernel(o, Scalar(3u), Scalar(5u)));

        Assert.Equal(Expected(5u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void StructWithReadOnlyMember_Swapped_ExchangesTheMembers(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchSwapStructKernel(o, Scalar(3u), Scalar(5u), 1));

        Assert.Equal(Expected(5u, 3u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void StructWithReadOnlyMember_ElementCopied_CopiesEveryMember(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignElementKernel(o, Scalar(3u), Scalar(5u)));

        Assert.Equal(Expected(11u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void StructWithReadOnlyArrayMember_Assigned_CopiesEveryMember(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();
        var h = new ReadOnlySlotArrays { Fixed = o, Free = o };
        var g = new ReadOnlySlotArrays { Fixed = r, Free = o };

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignArrayStructKernel(o, h, g));

        Assert.Equal(Expected(100u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void StructWithReadOnlyMember_InWithOfAnotherMember_KeepsTheReadOnlyMember(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchWithOtherMemberKernel(o, Scalar(3u)));

        Assert.Equal(Expected(6u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyMember_InWith_TakesTheNamedValue(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchWithReadOnlyMemberKernel(o, Scalar(1u)));

        Assert.Equal(Expected(9u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyScalarParameter_Assigned_KeepsTheNewValue(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignScalarParameterKernel(o, 3u));

        Assert.Equal(Expected(7u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyScalarParameter_Incremented_KeepsTheNewValue(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchIncrementScalarParameterKernel(o, 3u));

        Assert.Equal(Expected(4u), o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyScalarParameter_PassedByRef_KeepsTheNewValue(bool forceManaged)
    {
        var o = Output();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchRefScalarParameterKernel(o, 3u));

        Assert.Equal(Expected(9u), o);
    }

    // The slots that stay readable are not made writable by dropping the const
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArray_OnlyRead_SumsNeighbours(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchReadLoopKernel(o, r, 4));

        Assert.Equal([300u, 500u, 700u, 900u, 5u, 9u, 2u, 6u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlySharedMemoryMember_Assigned_HoldsTheNewMemory(bool forceManaged)
    {
        var data = new int[4];

        Run(forceManaged, () => ReadOnlySlotWriteKernels.LaunchAssignSharedMemoryMemberKernel(data, blockDimX: 4));

        Assert.Equal([1, 2, 3, 4], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayParameter_Reassigned_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchReassignedKernel(o, r));

        Assert.Equal([15u, 2u, 6u, 1u, 5u, 9u, 2u, 6u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    // The analyzer still reports this form (CURI0118) outside tests: it falls back to the declaration of the slot. The
    // expected values are the C# values, and the read-only array stays unchanged.
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayMember_InWithOfWritable_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchWithKernel(o, Arrays(o, r)));

        Assert.Equal(Expected(1u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayMember_InObjectInitializer_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchObjectInitializerKernel(o, r));

        Assert.Equal(Expected(200u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    // The analyzer still reports this form (CURI0118) outside tests: it falls back to the declaration of the slot. The
    // expected values are the C# values, and the read-only array stays unchanged.
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayMember_PassedByOut_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchOutIntoFieldKernel(o, Arrays(o, r)));

        Assert.Equal(Expected(1u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    // The analyzer still reports this form (CURI0118) outside tests: it falls back to the declaration of the slot. The
    // expected values are the C# values, and the read-only array stays unchanged.
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayParameter_PassedByRef_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchRefIntoSlotKernel(o, r));

        Assert.Equal(Expected(1u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    // The analyzer still reports this form (CURI0118) outside tests: it falls back to the declaration of the slot. The
    // expected values are the C# values, and the read-only array stays unchanged.
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayParameter_RefLocalReassigned_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchRefLocalSlotKernel(o, r));

        Assert.Equal(Expected(1u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayMember_CopiedToWritable_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchCopyToKernel(o, Arrays(o, r)));

        Assert.Equal([100u, 200u, 4u, 1u, 5u, 9u, 2u, 6u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayMember_TryCopiedToWritable_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchTryCopyToKernel(o, Arrays(o, r)));

        Assert.Equal([100u, 200u, 4u, 1u, 5u, 9u, 2u, 1u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayParameter_ReassignedThenFilled_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchFillKernel(o, r));

        Assert.Equal([3u, 8u, 8u, 8u, 5u, 9u, 2u, 6u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayParameter_ReassignedThenPassedByRef_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchRefArgumentKernel(o, r));

        Assert.Equal([3u, 6u, 4u, 1u, 5u, 9u, 2u, 6u], o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArrayParameter_ConditionallyWritable_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchConditionalKernel(o, r, true));

        Assert.Equal(Expected(4u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOnlyArray_PinnedAfterReassignment_WritesTheWritable(bool forceManaged)
    {
        var o = Output();
        var r = ReadOnly();

        Run(forceManaged, () => ReadOnlySlotArrayWriteKernels.LaunchFixedKernel(o, r));

        Assert.Equal(Expected(6u), o);
        Assert.Equal(ReadOnlyValues, r);
    }

    private static uint[] Output() => [.. OutputValues];

    private static uint[] ReadOnly() => [.. ReadOnlyValues];

    private static ReadOnlySlotScalar Scalar(uint scale) => new() { Scale = scale, N = scale + 1u };

    private static ReadOnlySlotArrays Arrays(uint[] writable, uint[] readOnly) =>
        new() { Fixed = readOnly, Free = writable };

    // The output after a kernel that stores its result in the first element, or the first two
    private static uint[] Expected(params uint[] first)
    {
        var o = Output();
        first.CopyTo(o, 0);
        return o;
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
