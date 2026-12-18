#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryGenericStructKernels"/> on CUDA and on both CPU paths (#543): a
/// <c>SharedMemory&lt;T&gt;</c> declared in a member of a generic struct is one buffer per closed struct type, the same
/// on the GPU and on the CPU paths.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryGenericStructTests : TranspilerTestBase
{
    private static int[] Lanes(int first) => Enumerable.Range(first, 32).ToArray();

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructGetter_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchGetterKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructSetter_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchSetterKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructSetter_DeconstructionAndParenthesizedTarget_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchDeconstructionSetterKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructSetter_DeconstructionWithAutoPropertyOfAnotherClosedType_KeepsItsScope(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchDeconstructionWithAutoPropertyKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructStaticMethod_TwoClosedTypes_ShareOneBuffer(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchStaticMethodKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(200), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericRefStructGetter_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchRefStructGetterKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructConstructor_EmptyCollectionExpression_WritesTheBufferOfItsClosedType(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchEmptyBagKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructConstructor_CreationBesideTheCollectionExpressions_WritesTheBufferOfItsClosedType(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchCreationBagKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructGetter_NullConditional_UsesTheBufferOfItsClosedType(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchNullConditionalGetterKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedTypeOfGenericStruct_TwoClosedOuters_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchNestedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructGetter_SameClosedTypeTwoValues_ShareMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchSameClosedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(200), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructUse_InsideAnotherUseOfTheSameClosedType_ReadsTheWrittenValue(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchNestedUseSameClosedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructUse_InsideAUseOfAnotherClosedType_ReadsFromItsOwnType(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchNestedUseOtherClosedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(200), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructGetter_InBarrierFreeDeviceFunction_ReadsTheKernelsBuffer(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchDeviceFunctionUseKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NonGenericStructGetter_Execution_KeepsOneBuffer(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchNonGenericKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructObjectInitializerForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchObjectInitializerFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructWithForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchWithFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructNestedInitializerForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchNestedInitializerFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructRefPropertyForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchRefPropertyFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructRefArgumentForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchRefArgumentFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructRefLikePropertyForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchRefLikePropertyFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructPointerPropertyForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchPointerPropertyFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructConstructorSetterForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchConstructorSetterFormKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructReadByEveryForm_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchReadFormsKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructPartialMembers_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchPartialMembersKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructPointerWrittenByAVoidExpressionBody_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchPointerStatementBodyKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    // mutant: ManagedConditionalAccessWriter writes no discard (the managed copy does not compile, CS0201)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructAssignedBehindConditionalAccessInForHead_TwoClosedTypes_KeepSeparateMemory(
        bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var cells = Enumerable.Range(0, 32)
            .Select(static lane => new SharedGenericPartialForms<byte> { Lane = lane })
            .ToArray();
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchConditionalInForHeadKernel(cells, output, blockDimX: 32));

        Assert.Equal(Lanes(1100), output);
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
