#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// A launch on the managed stack model from the static constructor or a static field initializer of the kernel's class
/// returns with the values of the kernel. The stack model runs the GPU threads on worker threads; the stack form of the
/// kernel and the managed versions of its device functions were static methods of the class, so a worker that called
/// one waited for the initialization of the class, which waited for the launch, and the launch never returned. Each
/// test reads the result of a class of its own (StaticConstructorStackLaunchState.cs), because a class is initialized
/// once per process.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public sealed class StaticConstructorStackLaunchTests
{
    // A lambda is compiled when it is first called: a class without a static constructor may be initialized when the
    // method that reads its field is compiled, which would happen before the execution is selected
    private static int[] ReadUnderManaged(Func<int[]> read)
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            return read();
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_StackKernelFromTheStaticConstructorOfItsClass_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => StackConstructorKernels.Values));
    }

    // One GPU thread: the launch still runs it on a worker thread
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StackKernelWithOneThreadFromTheStaticConstructorOfItsClass_ReturnsTheKernelValue()
    {
        Assert.Equal([1, 0, 0, 0], ReadUnderManaged(static () => StackConstructorOneThreadKernels.Values));
    }

    // The managed path picks the stack model for the kernel by itself
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_KernelThatNeedsTheStackModelFromTheStaticConstructorOfItsClass_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => HeldRefConstructorKernels.Values));
    }

    // Without a static constructor the class is initialized before the first read of a static field
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_KernelThatNeedsTheStackModelFromAStaticFieldInitializer_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => HeldRefInitializerKernels.Values));
    }

    // The class has no static field of its own, only a static property with an initializer
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StackKernelFromAStaticPropertyInitializer_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => StackPropertyInitializerKernels.Values));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_StackKernelCallsAPrivateFunctionOfItsClassFromTheStaticConstructor_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => OwnFunctionConstructorKernels.Values));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_StackKernelCallsAnInternalFunctionOfItsClassFromAStaticFieldInitializer_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => OwnFunctionInitializerKernels.Values));
    }

    // C# runs the static constructor at the first call of a method of the class. Roslyn does not show the static
    // constructor of a referenced assembly, so the generated call must still go through the class and not past it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_KernelCallsAFunctionOfAnotherAssemblysClassWithAStaticConstructor_RunsTheConstructorOnce()
    {
        var values = new int[2];
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            LibraryStaticConstructorKernels.LaunchLoadKernel(values, blockDimX: 2);
        }

        Assert.Equal([1, 1], values);
        Assert.Equal(1, LibStaticConstructorLog.Count);
    }

    // A member of an extension block is a static method of the class around the block, and so are its copies
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StackKernelCallsABlockFunctionOfItsClassFromTheStaticConstructor_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => BlockFunctionConstructorKernels.Values));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StackKernelCallsABlockFunctionOfItsClassFromAStaticFieldInitializer_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => BlockFunctionInitializerKernels.Values));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StackKernelCallsAWaitingBlockFunctionOfItsClassFromTheStaticConstructor_ReturnsTheKernelValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => BlockWaitConstructorKernels.Values));
    }

    // An operator macro finds its target by name, as the method of the class and not as the member of the block
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StackKernelCallsABlockFunctionThroughAnOperatorMacroFromTheStaticConstructor_ReturnsTheValues()
    {
        Assert.Equal([1, 2, 3, 4], ReadUnderManaged(static () => BlockMacroConstructorKernels.Values));
    }

    // The classes of the library have no static initialization, a static field initializer and a static constructor
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_KernelsCallBlockFunctionsOfAnotherAssembly_ReturnTheirValuesAndRunTheConstructorOnce()
    {
        var loaded = new int[3];
        var waited = new int[2];
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            LibraryBlockKernels.LaunchLoadKernel(loaded, [10], blockDimX: 1);
            LibraryBlockKernels.LaunchWaitKernel(waited, blockDimX: 2);
        }

        Assert.Equal([11, 12, 13], loaded);
        Assert.Equal([123, 234], waited);
        Assert.Equal(1, LibStaticConstructorLog.BlockCount);
    }
}
