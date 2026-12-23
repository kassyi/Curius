using Kassyi.Curius.Generated;
using ModuleContext = Kassyi.Curius.Generated.CuriusModuleContext_Kassyi_x00002eCurius_x00002eTests_x00002eCuda;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// CUDA modules and functions belong to the context they were loaded in: a launch uses the module of the context that
/// is current for it, whichever context launched the kernel first and whichever contexts were destroyed since.
/// </summary>
/// <remarks>
/// The launch tests run in a child process: they need a process in which the kernel has not been launched yet, and a
/// stale function handle crashes the process inside <c>cuLaunchKernel</c> instead of failing the test. The module test
/// runs in a child process as well: a second context with the whole module of this assembly loaded adds about 300 MB
/// to the private memory of the process, which the test host's memory budget leaves no room for.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
public class ModuleContextTests
{
    private const int Length = 64;

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_AfterIsolatedContextIsDestroyed_UsesModuleOfGlobalContext()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        if (!IsolatedTestProcess.IsChild(nameof(Launch_AfterIsolatedContextIsDestroyed_UsesModuleOfGlobalContext)))
        {
            IsolatedTestProcess.Run(typeof(ModuleContextTests),
                nameof(Launch_AfterIsolatedContextIsDestroyed_UsesModuleOfGlobalContext));
            return;
        }

        var isolated = CreateContext();
        using (new GpuKernelLoader.CudaContextScope(isolated))
        {
            AssertAddKernelAdds(seed: 1);
        }

        GpuKernelLoader.DestroyContext(isolated);
        AssertAddKernelAdds(seed: 2);

        // The driver may hand out the destroyed context's handle again; nothing of the old context may be reused
        var second = CreateContext();
        try
        {
            using (new GpuKernelLoader.CudaContextScope(second))
            {
                AssertAddKernelAdds(seed: 3);
            }
        }
        finally
        {
            GpuKernelLoader.DestroyContext(second);
        }

        AssertAddKernelAdds(seed: 4);
    }

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_InIsolatedContextAfterGlobal_UsesModuleOfIsolatedContext()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        if (!IsolatedTestProcess.IsChild(nameof(Launch_InIsolatedContextAfterGlobal_UsesModuleOfIsolatedContext)))
        {
            IsolatedTestProcess.Run(typeof(ModuleContextTests),
                nameof(Launch_InIsolatedContextAfterGlobal_UsesModuleOfIsolatedContext));
            return;
        }

        AssertAddKernelAdds(seed: 1);

        var isolated = CreateContext();
        try
        {
            using (new GpuKernelLoader.CudaContextScope(isolated))
            {
                AssertAddKernelAdds(seed: 2);
            }

            // Alternating contexts: each launch picks the function of its own context again
            AssertAddKernelAdds(seed: 3);
            using (new GpuKernelLoader.CudaContextScope(isolated))
            {
                AssertAddKernelAdds(seed: 4);
            }
        }
        finally
        {
            GpuKernelLoader.DestroyContext(isolated);
        }

        AssertAddKernelAdds(seed: 5);
    }

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_AfterShutdown_LoadsTheModuleAgain()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        if (!IsolatedTestProcess.IsChild(nameof(Launch_AfterShutdown_LoadsTheModuleAgain)))
        {
            IsolatedTestProcess.Run(typeof(ModuleContextTests), nameof(Launch_AfterShutdown_LoadsTheModuleAgain));
            return;
        }

        AssertAddKernelAdds(seed: 1);
        GpuKernelLoader.Shutdown();
        AssertAddKernelAdds(seed: 2);

        // A second shutdown with nothing launched in between, then a launch in an isolated context
        GpuKernelLoader.Shutdown();
        GpuKernelLoader.Shutdown();
        var isolated = CreateContext();
        try
        {
            using (new GpuKernelLoader.CudaContextScope(isolated))
            {
                AssertAddKernelAdds(seed: 3);
                GpuKernelLoader.Shutdown();
                AssertAddKernelAdds(seed: 4);
            }
        }
        finally
        {
            GpuKernelLoader.DestroyContext(isolated);
        }

        AssertAddKernelAdds(seed: 5);
    }

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void GetOrLoadModule_LoadsTheModuleOncePerContext()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        if (!IsolatedTestProcess.IsChild(nameof(GetOrLoadModule_LoadsTheModuleOncePerContext)))
        {
            IsolatedTestProcess.Run(typeof(ModuleContextTests), nameof(GetOrLoadModule_LoadsTheModuleOncePerContext));
            return;
        }

        var global = ModuleContext.GetOrLoadModule();
        Assert.Equal(global, ModuleContext.GetOrLoadModule());

        var isolated = CreateContext();
        try
        {
            using (new GpuKernelLoader.CudaContextScope(isolated))
            {
                var inIsolated = ModuleContext.GetOrLoadModule();
                Assert.NotEqual(global, inIsolated);
                Assert.Equal(inIsolated, ModuleContext.GetOrLoadModule());
            }
        }
        finally
        {
            GpuKernelLoader.DestroyContext(isolated);
        }

        Assert.Equal(global, ModuleContext.GetOrLoadModule());
    }

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void FirstLoad_WhileABlockingStreamCaptures_KeepsTheCaptureAndTheErrorReport()
    {
        // The load writes the globals of the error channel. A synchronous copy uses the legacy stream, which waits for
        // the blocking stream that captures: the copy failed, the capture was invalidated, and a failing check of the
        // module reported nothing.
        // mutant: DeviceErrorSlot.cs:WriteGlobal `cuMemcpyHtoDAsync_v2(..., stream)` -> `cuMemcpyHtoD_v2(...)`
        // mutant: DeviceErrorSlot.cs:ConfigureModule body removed (the check traps with a CudaException)
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(FirstLoad_WhileABlockingStreamCaptures_KeepsTheCaptureAndTheErrorReport);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ModuleContextTests), Name);
            return;
        }

        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, 0)); // CU_STREAM_DEFAULT: blocking
        try
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.Global));
            var module = IntPtr.Zero;
            var failure = Record.Exception(() => module = ModuleContext.GetOrLoadModule());
            var queried = CudaDriverApi.cuStreamIsCapturing(stream, out var status);
            var ended = CudaDriverApi.cuStreamEndCapture(stream, out var graph);

            Assert.Null(failure);
            Assert.NotEqual(IntPtr.Zero, module);
            Assert.Equal(CUresult.CudaSuccess, queried);
            Assert.Equal(CUstreamCaptureStatus.Active, status);
            Assert.Equal(CUresult.CudaSuccess, ended);
            CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        }
        finally
        {
            CudaDriverApi.cuStreamDestroy(stream);
        }

        int[] data = [1, 2, 3, 4];
        var result = new int[256];
        var reported = Assert.Throws<InvalidOperationException>(() =>
            Kassyi.Curius.Tests.Shared.Runtime.DeviceErrorChannelKernels.LaunchConcurrentTrapAllThreadsKernel(
                data, result, gridDimX: 4, blockDimX: 64));
        Assert.Equal(nameof(CuriusErrorCode.InvalidOperation), reported.Data["Curius.ErrorCode"]);
    }

    // Launches AddKernel in the context current on this thread and checks every element; the inputs depend on seed, so
    // an output left from an earlier launch does not pass
    private static void AssertAddKernelAdds(int seed)
    {
        var a = new int[Length];
        var b = new int[Length];
        var c = new int[Length];
        var expected = new int[Length];
        for (var i = 0; i < Length; i++)
        {
            a[i] = i * 3 + seed * 1000;
            b[i] = i * 7 - seed;
            c[i] = -1;
            expected[i] = a[i] + b[i];
        }

        ModuleContextKernels.LaunchAddKernel(a, b, c, blockDimX: Length);
        Assert.Equal(expected, c);
    }

    // A new context, not left current on this thread (cuCtxCreate pushes it)
    private static IntPtr CreateContext()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out var context, 0, device));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
        return context;
    }
}
