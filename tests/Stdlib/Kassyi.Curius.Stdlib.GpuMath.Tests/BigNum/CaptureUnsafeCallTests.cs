#nullable enable
namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// An allocation that misses the pool calls <c>cuMemAlloc</c>, which the driver forbids while the calling thread
/// captures in global or thread-local mode. Curius makes the call in relaxed capture mode, so it allocates and the
/// capture stays valid, in the global context and in the context of an isolated workspace.
/// </summary>
/// <remarks>
/// The forbidding modes run in a child process: in a context of <c>cuCtxCreate</c> the driver ends the process with an
/// access violation instead of returning the error (NVIDIA bug 7081224), which would end the test host if the call were
/// not made in relaxed mode.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class CaptureUnsafeCallTests
{
    // A new workspace has an empty pool, so a number of this size always calls cuMemAlloc
    private const int Words = 1 << 20;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AllocationMissingThePool_DuringThreadLocalCapture_Allocates()
    {
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(AllocationMissingThePool_DuringThreadLocalCapture_Allocates);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(CaptureUnsafeCallTests), Name);
            return;
        }

        AssertAllocationSucceeds(CUstreamCaptureMode.ThreadLocal);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AllocationMissingThePool_DuringGlobalCapture_Allocates()
    {
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(AllocationMissingThePool_DuringGlobalCapture_Allocates);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(CaptureUnsafeCallTests), Name);
            return;
        }

        AssertAllocationSucceeds(CUstreamCaptureMode.Global);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AllocationMissingThePool_InIsolatedContextDuringThreadLocalCapture_Allocates()
    {
        CudaCapability.EnsureGpuAvailable();
        const string Name =
            nameof(AllocationMissingThePool_InIsolatedContextDuringThreadLocalCapture_Allocates);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(CaptureUnsafeCallTests), Name);
            return;
        }

        AssertAllocationSucceeds(CUstreamCaptureMode.ThreadLocal, useIsolatedContext: true);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AllocationMissingThePool_DuringRelaxedCapture_Allocates()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
        long allocationsBefore = workspace.GetMemoryStatistics().DriverAllocations;

        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(workspace.Stream, CUstreamCaptureMode.Relaxed));
        Exception? thrown;
        try
        {
            thrown = Record.Exception(() => new GpuBigUInt(workspace, Words).Dispose());
        }
        finally
        {
            var end = EndCapture(workspace.Stream);
            Assert.Equal(CUresult.CudaSuccess, end);
        }

        Assert.Null(thrown);
        Assert.Equal(allocationsBefore + 1, workspace.GetMemoryStatistics().DriverAllocations);
    }

    private static void AssertAllocationSucceeds(CUstreamCaptureMode mode, bool useIsolatedContext = false)
    {
        // mutant: RelaxedDriverCalls.cs:MemAlloc `RelaxedCaptureMode.TryEnter(out var relaxed)` replaced by a default
        // scope (the driver refuses the allocation, or in a context of cuCtxCreate ends the process)
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext);
        using var scope = workspace.ActivateContext();
        long allocationsBefore = workspace.GetMemoryStatistics().DriverAllocations;

        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(workspace.Stream, mode));
        var thrown = Record.Exception(() => new GpuBigUInt(workspace, Words).Dispose());
        var end = EndCapture(workspace.Stream);

        Assert.Null(thrown);
        Assert.Equal(CUresult.CudaSuccess, end);
        Assert.Equal(allocationsBefore + 1, workspace.GetMemoryStatistics().DriverAllocations);
    }

    private static CUresult EndCapture(IntPtr stream)
    {
        var end = CudaDriverApi.cuStreamEndCapture(stream, out var graph);
        if (graph != IntPtr.Zero)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        }

        return end;
    }
}
