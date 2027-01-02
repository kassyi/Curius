#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryGenericDisposeKernels"/> on CUDA and on both CPU paths: a <c>SharedMemory&lt;T&gt;</c>
/// declared in the <c>Dispose</c> of a generic struct is one buffer per closed struct type, whichever form of
/// <c>using</c> calls it.
/// </summary>
/// <remarks>
/// mutant: the scope around the using is left out (<c>ManagedTypeKeyedMembers.FindDisposeStruct</c> returns null): the
/// managed path gives 200 + lane.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryGenericDisposeTests : TranspilerTestBase
{
    private static int[] Lanes(int first) => Enumerable.Range(0, 32).Select(lane => first + lane).ToArray();

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Statement_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged, () => SharedMemoryGenericDisposeKernels.LaunchStatementKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    // mutant: ManagedTypeKeyedMembers.GetDisposeStruct returns null: the managed path gives 200 + lane
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void HeldAcrossSplit_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchHeldAcrossSplitKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Expression_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged, () => SharedMemoryGenericDisposeKernels.LaunchExpressionKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Variable_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged, () => SharedMemoryGenericDisposeKernels.LaunchVariableKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Declaration_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchDeclarationKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void LabeledDeclaration_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchLabeledDeclarationKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStruct_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged, () => SharedMemoryGenericDisposeKernels.LaunchRefStructKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitImplementation_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchExplicitImplementationKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedStruct_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchNestedStructKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void MemberOfDispose_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchMemberOfDisposeKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoVariables_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchTwoVariablesKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedClosedTypes_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchNestedClosedTypesKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DeviceFunction_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericDisposeKernels.LaunchDeviceFunctionKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void UseInBody_OfAnotherDeclaration_KeepsTheScopeOfItsOwnType(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged, () => SharedMemoryGenericDisposeKernels.LaunchUseInBodyKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(300), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void OutVariable_InTheExpressionBodyOfDispose_IsDeclared(bool forceManaged)
    {
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericDisposeKernels.LaunchOutVariableKernel(output, blockDimX: 32));

        Assert.Equal(Enumerable.Range(0, 32).Select(lane => lane / 10 * 100 + lane % 10), output);
    }

    // mutant: one begin after the last variable (ScopeDispose, VisitBlock): the first variable reads an empty buffer
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Variables_LaterInitializerThrows_DisposesTheFirstInItsScope()
    {
        Skip.If(IsCudaDialect, "The release CUDA build ends the kernel at the division and disposes nothing.");
        var output = new int[1];
        var other = new int[1];

        Assert.Throws<DivideByZeroException>(() => Run(true,
            () => SharedMemoryGenericDisposeKernels.LaunchThrowingVariableKernel(output, other, 0, blockDimX: 1)));

        Assert.Equal(100, output[0]);
    }

    // mutant: one begin after the last variable (ScopeDispose, VisitBlock): the first variable reads an empty buffer
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DeclarationVariables_LaterInitializerThrows_DisposesTheFirstInItsScope()
    {
        Skip.If(IsCudaDialect, "The release CUDA build ends the kernel at the division and disposes nothing.");
        var output = new int[1];
        var other = new int[1];

        Assert.Throws<DivideByZeroException>(() => Run(true,
            () => SharedMemoryGenericDisposeKernels.LaunchThrowingDeclarationVariableKernel(output, other, 0,
                blockDimX: 1)));

        Assert.Equal(100, output[0]);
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
