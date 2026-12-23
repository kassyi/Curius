#nullable enable
using System.Numerics;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// A <see cref="GpuWorkspace"/> belongs to the execution mode it was created in: its buffers are device memory on the
/// GPU and host memory in CPU fallback mode. Using it in the other mode throws before any memory is read (#3018), and
/// disposing it or its numbers there releases them as usual.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class WorkspaceExecutionModeTests
{
    private const int Words = 4;

    // The accessors come first: when one of them stops checking, the test fails there and never runs an operation,
    // which would end the process or fault the GPU
    private static void AssertRefused(GpuWorkspace workspace, GpuBigUInt a, GpuBigUInt b, GpuBigUInt result)
    {
        Assert.Throws<InvalidOperationException>(() => workspace.Provider);
        Assert.Throws<InvalidOperationException>(() => workspace.MemoryManager);
        Assert.Throws<InvalidOperationException>(() => workspace.Stream);
        Assert.Throws<InvalidOperationException>(() => a.ToProxy());
        Assert.Throws<InvalidOperationException>(() => ((GpuBigUIntView)a).ToProxy());

        Assert.Throws<InvalidOperationException>(workspace.ThrowIfDeviceErrors);
        Assert.Throws<InvalidOperationException>(() => new GpuBigUInt(workspace, Words));
        Assert.Throws<InvalidOperationException>(() => a.ToBigInteger());
        Assert.Throws<InvalidOperationException>(() => GpuBigIntMath.Add(a, b, result));
        Assert.Throws<InvalidOperationException>(() => GpuBigIntMath.Mul(a, b, result));

        // These two call the CPU code without the provider
        Assert.Throws<InvalidOperationException>(() => GpuBigIntDivRem.ModPow(a, b, b, a));
        Assert.Throws<InvalidOperationException>(() => GpuBigIntDivRem.Sqrt(a, b));

        // The provider is a singleton, which a caller can hold across the change of the mode
        var provider = CuriusKernelProvider.Instance;
        Assert.Throws<InvalidOperationException>(() => provider.Add(workspace, a, b, result));
        Assert.Throws<InvalidOperationException>(() => provider.IsZero(workspace, a));
        Assert.Throws<InvalidOperationException>(() => provider.Mul(workspace, a, b, result));
        Assert.Throws<InvalidOperationException>(() => provider.Gcd(workspace, a, b, result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.SadPath)]
    public void GpuWorkspace_UsedInCpuFallbackMode_ThrowsAndStaysUsableOnTheGpu(bool isolated)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(4096, useIsolatedContext: isolated);
        using var scope = workspace.ActivateContext();
        using var a = GpuBigUInt.FromBigInteger(workspace, 1000, Words);
        using var b = GpuBigUInt.FromBigInteger(workspace, 234, Words);
        using var result = new GpuBigUInt(workspace, 2 * Words);

        using (CpuFallbackScope.Enter())
        {
            AssertRefused(workspace, a, b, result);
        }

        GpuBigIntMath.Add(a, b, result);
        Assert.Equal(new BigInteger(1234), result.ToBigInteger());
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CpuFallbackWorkspace_UsedOnTheGpu_ThrowsAndStaysUsableOnTheCpu()
    {
        CudaCapability.EnsureGpuAvailable();
        GpuWorkspace workspace;
        GpuBigUInt a, b, result;
        using (CpuFallbackScope.Enter())
        {
            workspace = new GpuWorkspace(4096);
            a = GpuBigUInt.FromBigInteger(workspace, 1000, Words);
            b = GpuBigUInt.FromBigInteger(workspace, 234, Words);
            result = new GpuBigUInt(workspace, 2 * Words);
        }

        using (workspace)
        using (a)
        using (b)
        using (result)
        {
            AssertRefused(workspace, a, b, result);

            using (CpuFallbackScope.Enter())
            {
                GpuBigIntMath.Add(a, b, result);
                Assert.Equal(new BigInteger(1234), result.ToBigInteger());
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void MemoryManager_HeldAcrossAChangeOfTheMode_RefusesToAllocateAndFreesInItsOwnMode(bool createdOnCpu)
    {
        // mutant: DefaultGpuMemoryManager.Allocate without ThrowIfExecutionModeChanged
        CudaCapability.EnsureGpuAvailable();
        var previous = GpuKernelLoader.ForceCpuFallback;
        try
        {
            GpuKernelLoader.ForceCpuFallback = createdOnCpu;
            using var workspace = new GpuWorkspace(4096);
            var manager = workspace.MemoryManager;
            var array = new GpuBigUIntArray(workspace, 3, Words);
            using (var temp = manager.AllocateTemp(Words))
            {
                GpuKernelLoader.ForceCpuFallback = !createdOnCpu;
                Assert.Throws<InvalidOperationException>(() => manager.Allocate(Words));
                Assert.Throws<InvalidOperationException>(() => array.ToProxy());
                Assert.Equal(2, workspace.GetMemoryStatistics().LiveBuffers);
            }

            // The scope above freed its buffer in the other mode
            Assert.Equal(1, workspace.GetMemoryStatistics().LiveBuffers);
            array.Dispose();
            workspace.TrimMemoryPool();

            Assert.Equal(!createdOnCpu, GpuKernelLoader.ForceCpuFallback);
            var statistics = workspace.GetMemoryStatistics();
            Assert.Equal((0, 0), (statistics.LiveBuffers, statistics.PooledBuffers));
            Assert.Equal(statistics.DriverAllocations, statistics.DriverFrees);
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = previous;
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_CompiledGraphInCpuFallbackMode_ReturnsItsBuffers()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(4096);
        using (workspace.ActivateContext())
        {
            using var a = GpuBigUInt.FromBigInteger(workspace, 1000, Words);
            using var b = GpuBigUInt.FromBigInteger(workspace, 234, Words);
            var graph = ((GpuBigIntExpr)new GpuBigInt(a.AsBorrowed(), false) *
                         new GpuBigInt(b.AsBorrowed(), false)).CompileToGraph(workspace);

            using (CpuFallbackScope.Enter())
            {
                graph.Dispose();
                Assert.True(GpuKernelLoader.ForceCpuFallback);
            }

            // Only a and b are left
            Assert.Equal(2, workspace.GetMemoryStatistics().LiveBuffers);
            Assert.Equal(0, workspace.GetMemoryStatistics().DeferredBuffers);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_InTheOtherExecutionMode_ReleasesTheBuffersAndKeepsTheModeOfTheCaller(bool createdOnCpu,
        bool isolated)
    {
        CudaCapability.EnsureGpuAvailable();
        var previous = GpuKernelLoader.ForceCpuFallback;
        try
        {
            GpuKernelLoader.ForceCpuFallback = createdOnCpu;
            var workspace = new GpuWorkspace(4096, useIsolatedContext: isolated);
            GpuBigUInt number;
            GpuBigUIntArray array;
            using (workspace.ActivateContext())
            {
                number = GpuBigUInt.FromBigInteger(workspace, 1000, Words);
                array = new GpuBigUIntArray(workspace, 3, Words);
            }

            Assert.Equal(2, workspace.GetMemoryStatistics().LiveBuffers);

            GpuKernelLoader.ForceCpuFallback = !createdOnCpu;
            number.Dispose();
            array.Dispose();
            Assert.Equal(0, workspace.GetMemoryStatistics().LiveBuffers);
            workspace.Dispose();

            Assert.Equal(!createdOnCpu, GpuKernelLoader.ForceCpuFallback);
            var statistics = workspace.GetMemoryStatistics();
            Assert.Equal(statistics.DriverAllocations, statistics.DriverFrees);
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = previous;
        }

        using var next = new GpuWorkspace(4096);
        using var value = GpuBigUInt.FromBigInteger(next, 77, Words);
        Assert.Equal(new BigInteger(77), value.ToBigInteger());
    }
}
