using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// The global context is the primary context of device 0. A reset of the primary context by another component of the
/// process frees the page-locked memory Curius keeps in it, so Curius refuses to use the context afterwards instead of reading
/// freed memory, also after the context has been initialized again under the same handle.
/// </summary>
/// <remarks>
/// The reset test runs in a child process: a reset cannot be undone for Curius, and a missing check ends the process with
/// an access violation.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class GlobalContextTests
{
    private const int Length = 64;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void GlobalContext_AfterInitialization_IsThePrimaryContext()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var global = GpuKernelLoader.GlobalContext;

        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxRetain(out var primary, device));
        CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxRelease_v2(device));

        Assert.Equal(primary, global);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_AfterPrimaryContextReset_ThrowsInvalidOperation()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Launch_AfterPrimaryContextReset_ThrowsInvalidOperation);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GlobalContextTests), Name);
            return;
        }

        // The sequence of a component using the CUDA Runtime beside Curius: cudaMalloc, cudaDeviceReset, cudaMalloc. The
        // Runtime calls are written as their driver equivalents, so the test needs no CUDA Runtime library.
        AssertAddKernelAdds();
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        AllocateAndFreeInPrimaryContext(device);

        CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxReset_v2(device));
        AssertRefused();

        // The Runtime initializes the primary context again on its next call; the handle stays the same
        var reinitialized = AllocateAndFreeInPrimaryContext(device);
        Assert.Equal(GpuKernelLoader.GlobalContext, reinitialized);
        AssertRefused();
        AssertRefused();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Scope_OnOtherContextAfterPrimaryContextReset_ThrowsInvalidOperation()
    {
        // Each launch and copy reads the device error slot, which is memory of the global context, so a scope on a
        // context of its own (the context of an isolated workspace) is refused after a reset too.
        // mutant: GpuKernelLoader.cs:CudaContextScope the `|| explicitContext is not null` of the reset check removed
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Scope_OnOtherContextAfterPrimaryContextReset_ThrowsInvalidOperation);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GlobalContextTests), Name);
            return;
        }

        var isolated = IsolatedContext.Create();
        try
        {
            AssertAddKernelAdds();
            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
            CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxReset_v2(device));

            var refused = Assert.Throws<InvalidOperationException>(() => isolated.Run(static () => { }));
            Assert.Contains("was reset", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            isolated.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Scope_OnIsolatedContextAfterAResetBetweenTwoScopes_ThrowsInvalidOperation()
    {
        // A scope that is not inside an open scope of the same context checks the primary context, also when an earlier
        // scope of that context passed the check.
        // mutant: GpuKernelLoader.cs:CudaContextScope the reset check of an explicit context always skipped
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Scope_OnIsolatedContextAfterAResetBetweenTwoScopes_ThrowsInvalidOperation);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GlobalContextTests), Name);
            return;
        }

        var isolated = IsolatedContext.Create();
        try
        {
            AssertAddKernelAdds();
            using (new GpuKernelLoader.CudaContextScope(isolated.Handle))
            {
            }

            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
            CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxReset_v2(device));

            var refused = Assert.Throws<InvalidOperationException>(() =>
            {
                using var scope = new GpuKernelLoader.CudaContextScope(isolated.Handle);
            });
            Assert.Contains("was reset", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            isolated.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Scope_OnIsolatedContextAfterAResetBeforeTheOuterScope_ThrowsAtTheOuterScope()
    {
        // The outer scope is the one that checks: a nested scope of the same context is never reached.
        // mutant: GpuKernelLoader.cs:CudaContextScope the reset check of an explicit context always skipped
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Scope_OnIsolatedContextAfterAResetBeforeTheOuterScope_ThrowsAtTheOuterScope);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GlobalContextTests), Name);
            return;
        }

        var isolated = IsolatedContext.Create();
        try
        {
            AssertAddKernelAdds();
            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
            CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxReset_v2(device));

            var nestedOpened = false;
            var refused = Assert.Throws<InvalidOperationException>(() =>
            {
                using var outer = new GpuKernelLoader.CudaContextScope(isolated.Handle);
                nestedOpened = true;
            });
            Assert.Contains("was reset", refused.Message, StringComparison.Ordinal);
            Assert.False(nestedOpened);
        }
        finally
        {
            isolated.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Scope_NestedInScopeOfTheSameContextAfterAReset_IsNotChecked()
    {
        // Documented limit: a scope inside an open scope of the same isolated context relies on the check of the outer
        // scope, so a reset made inside the outer scope is not found by the nested one.
        // mutant: none; documents the skip, which
        // Scope_OnIsolatedContextAfterAResetBetweenTwoScopes_ThrowsInvalidOperation bounds
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Scope_NestedInScopeOfTheSameContextAfterAReset_IsNotChecked);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GlobalContextTests), Name);
            return;
        }

        var isolated = IsolatedContext.Create();
        try
        {
            AssertAddKernelAdds();
            using (new GpuKernelLoader.CudaContextScope(isolated.Handle))
            {
                CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
                CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxReset_v2(device));

                var nested = Record.Exception(() =>
                {
                    using var inner = new GpuKernelLoader.CudaContextScope(isolated.Handle);
                });
                Assert.Null(nested);
            }
        }
        finally
        {
            isolated.Dispose();
        }
    }

    private static void AssertRefused()
    {
        var thrown = Record.Exception(AssertAddKernelAdds);
        var refused = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains("was reset", refused.Message, StringComparison.Ordinal);
    }

    // cudaMalloc + cudaFree: retains the primary context (initializing it again after a reset) and keeps the retain, as
    // the CUDA Runtime does, makes it current and allocates in it; returns the primary context handle
    private static IntPtr AllocateAndFreeInPrimaryContext(int device)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxRetain(out var primary, device));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(primary));
        try
        {
            CudaException.ThrowIfError(CudaDriverApi.cuMemAlloc_v2(out var pointer, 256));
            CudaException.ThrowIfError(CudaDriverApi.cuMemFree_v2(pointer));
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
        }

        return primary;
    }

    private static void AssertAddKernelAdds()
    {
        var a = new int[Length];
        var b = new int[Length];
        var c = new int[Length];
        var expected = new int[Length];
        for (var i = 0; i < Length; i++)
        {
            a[i] = i * 3;
            b[i] = i * 7;
            c[i] = -1;
            expected[i] = a[i] + b[i];
        }

        ModuleContextKernels.LaunchAddKernel(a, b, c, blockDimX: Length);
        Assert.Equal(expected, c);
    }
}
