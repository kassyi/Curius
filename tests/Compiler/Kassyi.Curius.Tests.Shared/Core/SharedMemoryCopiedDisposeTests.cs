#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryCopiedDisposeKernels"/> on CUDA and on both CPU paths: a member of a generic struct that
/// the managed path copies for an operator macro keeps one buffer per closed struct type.
/// </summary>
/// <remarks>
/// mutants: the copy keeps the key without the salt (<c>SaltTypeKeyedSite</c>); a copied using opens no scope
/// (<c>OpenDisposeScope</c> returns null): the managed path gives 200 + lane.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryCopiedDisposeTests : TranspilerTestBase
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

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchStatementKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DeclarationNextToOneWithoutCopy_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];
        var plain = new int[32];

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchDeclarationKernel(output, other, plain, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        // Disposed last
        Assert.Equal(Lanes(400), other);
        Assert.Equal(Lanes(300), plain);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStruct_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchRefStructKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Property_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchPropertyKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void PropertyOfDispose_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchPropertyOfDisposeKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedAndTwoVariables_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchUseInBodyKernel(output, other, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Iterator_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];
        var sum = new int[32];

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchIteratorKernel(output, other, sum, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
        Assert.Equal(Enumerable.Repeat(123, 32), sum);
    }

    // mutant: no end of the scope after the Dispose (OpenDisposeScope): the memory of the outer Dispose takes the key of
    // the inner closed type, and the first closed type reads 200 + lane
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DisposeInDispose_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];
        var other = new int[32];
        var inner = new int[32];

        Run(forceManaged,
            () => SharedMemoryCopiedDisposeKernels.LaunchDisposeInDisposeKernel(output, other, inner, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
        Assert.Equal(Lanes(200), other);
        Assert.Equal(Lanes(300), inner);
    }

    // mutant: one begin after the last variable (OpenResources): the first variable reads an empty buffer
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DeclarationVariables_LaterInitializerThrows_DisposesTheFirstInItsScope()
    {
        Skip.If(IsCudaDialect, "The release CUDA build ends the kernel at the division and disposes nothing.");
        var output = new int[1];
        var other = new int[1];

        Assert.Throws<DivideByZeroException>(() => Run(true,
            () => SharedMemoryCopiedDisposeKernels.LaunchThrowingVariableKernel(output, other, 0, blockDimX: 1)));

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
