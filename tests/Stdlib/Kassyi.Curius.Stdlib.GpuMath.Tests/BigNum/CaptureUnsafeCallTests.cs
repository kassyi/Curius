#nullable enable
using System.Buffers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The driver calls of GpuMath during a capture that the user started on the workspace stream. A copy from host memory
/// is refused before the driver is called, in every mode. An allocation that misses the pool calls <c>cuMemAlloc</c>,
/// which the driver forbids while the calling thread captures in global or thread-local mode. Curius makes the call in relaxed capture mode, so it allocates and the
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

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CopyFromHost_DuringCapture_ThrowsAndTheCaptureStaysValid()
    {
        // The graph would keep the address of the pooled host array, so a later launch would read other words
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(CopyFromHost_DuringCapture_ThrowsAndTheCaptureStaysValid);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(CaptureUnsafeCallTests), Name);
            return;
        }

        foreach (var useIsolatedContext in new[] { false, true })
        {
            AssertCopyFromHostIsRefused(CUstreamCaptureMode.Relaxed, useIsolatedContext);
            AssertCopyFromHostIsRefused(CUstreamCaptureMode.ThreadLocal, useIsolatedContext);
            AssertCopyFromHostIsRefused(CUstreamCaptureMode.Global, useIsolatedContext);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CountOfAKnownLength_ReplayedAfterTheHostMemoryIsReused_KeepsTheLength()
    {
        // mutant: VectorCountExpression.cs:WriteHostCount the length copied from a host array instead of WriteWord
        // (refused in a capture)
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
        using var values = new GpuBigIntArray(workspace, 5, 2);
        using var graph = values.AsVectorizedEnumerable().Count().CompileToGraph(workspace);

        for (var i = 0; i < 3; i++)
        {
            OverwriteFreedHostMemory();
            graph.Execute();
            Assert.Equal(5, graph.Result.ToBigInteger());
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Average_DuringCapture_ThrowsAndReturnsItsBuffers()
    {
        // mutant: GpuBigNumberStackLinqExtensions.cs:CreateFromUInt32 `sig.Dispose()` removed
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
        using var first = GpuBigUInt.FromBigInteger(workspace, 10, 2);
        using var second = GpuBigUInt.FromBigInteger(workspace, 20, 2);
        var values = new[] { first, second };
        var liveBefore = workspace.GetMemoryStatistics().LiveBuffers;

        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(workspace.Stream, CUstreamCaptureMode.Relaxed));
        var thrown = Record.Exception(() => values.AsStackEnumerable().Average().Dispose());
        var end = EndCapture(workspace.Stream);

        Assert.IsType<NotSupportedException>(thrown);
        Assert.Equal(CUresult.CudaSuccess, end);
        Assert.Equal(liveBefore, workspace.GetMemoryStatistics().LiveBuffers);
    }

    // Fills the arrays of the pool and the memory of collected arrays of 1 to 40 words with other values
    private static void OverwriteFreedHostMemory()
    {
        for (var length = 1; length <= 4096; length *= 2)
        {
            var rented = new uint[40][];
            for (var i = 0; i < rented.Length; i++)
            {
                rented[i] = ArrayPool<uint>.Shared.Rent(length);
                Array.Fill(rented[i], uint.MaxValue);
            }

            foreach (var array in rented)
            {
                ArrayPool<uint>.Shared.Return(array);
            }
        }

        for (var round = 0; round < 2; round++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            var filler = new uint[4000][];
            for (var i = 0; i < filler.Length; i++)
            {
                filler[i] = new uint[1 + i % 40];
                Array.Fill(filler[i], uint.MaxValue);
            }

            GC.KeepAlive(filler);
        }
    }

    private static void AssertCopyFromHostIsRefused(CUstreamCaptureMode mode, bool useIsolatedContext)
    {
        // mutant: KernelMemoryHandler.cs:CopyHostToDevice `StreamCaptureGuard.IsCapturing(stream)` replaced by false
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext);
        using var scope = workspace.ActivateContext();
        var liveBefore = workspace.GetMemoryStatistics().LiveBuffers;

        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(workspace.Stream, mode));
        var fromBigInteger = Record.Exception(() => GpuBigUInt.FromBigInteger(workspace, 12345, 4).Dispose());
        var fromArray = Record.Exception(() => new GpuBigUInt(workspace, [1u, 2u]).Dispose());
        var status = CudaDriverApi.cuStreamIsCapturing(workspace.Stream, out var capture);
        var end = EndCapture(workspace.Stream);

        Assert.IsType<NotSupportedException>(fromBigInteger);
        Assert.IsType<NotSupportedException>(fromArray);
        Assert.Equal((CUresult.CudaSuccess, CUstreamCaptureStatus.Active), (status, capture));
        Assert.Equal(CUresult.CudaSuccess, end);
        Assert.Equal(liveBefore, workspace.GetMemoryStatistics().LiveBuffers);

        using var after = GpuBigUInt.FromBigInteger(workspace, 12345, 4);
        Assert.Equal(12345, after.ToBigInteger());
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
