using System.Runtime.CompilerServices;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// A <see cref="GpuWorkspace"/> that is finalized or disposed without a usable driver (the driver is unsupported, or
/// the primary context was reset by another component of the process) releases nothing and does not throw on the
/// finalizer thread, which would end the process.
/// </summary>
/// <remarks>
/// Every test with a finalizer runs in a child process: a missing guard ends the process. The unsupported driver is
/// simulated process-wide (<see cref="GpuKernelLoader.SimulateDriverStateForTests"/>), which only a child may do; the
/// reset is a real <c>cuDevicePrimaryCtxReset</c>.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class GpuWorkspaceTeardownTests
{
    private const int Words = 64;
    private const string SimulatedReason = "Simulated unsupported driver.";

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Finalizer_AfterPrimaryContextReset_DoesNotEndTheProcess()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Finalizer_AfterPrimaryContextReset_DoesNotEndTheProcess);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        var workspace = CreateWorkspace();
        PrimaryContextReset.Run();

        AssertFinalized(workspace);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_AfterPrimaryContextReset_ThrowsAggregateWithTheResetError()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Dispose_AfterPrimaryContextReset_ThrowsAggregateWithTheResetError);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        var workspace = new GpuWorkspace(Words);
        PrimaryContextReset.Run();

        var thrown = Assert.Throws<AggregateException>(workspace.Dispose);

        var inner = Assert.IsType<InvalidOperationException>(Assert.Single(thrown.InnerExceptions));
        Assert.Contains("was reset", inner.Message, StringComparison.Ordinal);
        // The workspace is disposed: a second call does nothing
        workspace.Dispose();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Finalizer_IsolatedAfterPrimaryContextReset_DoesNotEndTheProcess()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Finalizer_IsolatedAfterPrimaryContextReset_DoesNotEndTheProcess);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        // The isolated context survives the reset, but the page-locked error slot of the global context does not
        var workspace = CreateIsolatedWorkspace();
        PrimaryContextReset.Run();

        AssertFinalized(workspace);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_IsolatedAfterPrimaryContextReset_ThrowsAggregateWithTheResetError()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Dispose_IsolatedAfterPrimaryContextReset_ThrowsAggregateWithTheResetError);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        var workspace = new GpuWorkspace(Words, useIsolatedContext: true);
        PrimaryContextReset.Run();

        var thrown = Assert.Throws<AggregateException>(workspace.Dispose);

        var inner = Assert.IsType<InvalidOperationException>(Assert.Single(thrown.InnerExceptions));
        Assert.Contains("was reset", inner.Message, StringComparison.Ordinal);
        workspace.Dispose();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Values_OfIsolatedWorkspaceDisposedAfterReset_ThrowObjectDisposed()
    {
        // mutant: GpuWorkspace.cs:DisposeCore `_manager?.Abandon();` removed (an operation ends the process)
        // mutant: DefaultGpuMemoryManager.cs:Abandon `live.TryRetire(live.Generation);` removed (the value still gives
        //         its pointer); removed together with the TryRemove, the free of a value ends the process
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Values_OfIsolatedWorkspaceDisposedAfterReset_ThrowObjectDisposed);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        var workspace = new GpuWorkspace(Words, useIsolatedContext: true);
        GpuBigUInt value;
        using (workspace.ActivateContext())
        {
            value = GpuBigUInt.FromBigInteger(workspace, 5, Words);
        }

        PrimaryContextReset.Run();
        Assert.Throws<AggregateException>(workspace.Dispose);

        Assert.Throws<ObjectDisposedException>(() => value.DevicePointer);
        Assert.Throws<ObjectDisposedException>(() => value.IsZero());
        Assert.Throws<ObjectDisposedException>(() => value.ToBigInteger());
        Assert.Throws<ObjectDisposedException>(() => new GpuBigUInt(workspace, Words));
        Assert.Throws<ObjectDisposedException>(() => GpuBigIntMath.Add(value, value, value));
        // The buffer went with its context: there is nothing to free
        value.Dispose();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Ctor_SharedAfterReset_ThrowsTheResetErrorOnce()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Ctor_SharedAfterReset_ThrowsTheResetErrorOnce);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        PrimaryContextReset.Run();

        var thrown = Assert.Throws<InvalidOperationException>(static () => new GpuWorkspace(Words));

        Assert.Contains("was reset", thrown.Message, StringComparison.Ordinal);
        // The exception of the constructor itself reaches the caller; the release in its catch block throws no second one
        Assert.DoesNotContain("DisposeCore", thrown.StackTrace, StringComparison.Ordinal);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Finalizer_OnUnsupportedDriver_DoesNotEndTheProcess()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Finalizer_OnUnsupportedDriver_DoesNotEndTheProcess);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        var workspace = CreateWorkspace();

        using (GpuKernelLoader.SimulateDriverStateForTests(CudaDriverState.Unsupported, SimulatedReason))
        {
            AssertFinalized(workspace);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Ctor_OnUnsupportedDriver_ThrowsNotSupportedAndTheFinalizerDoesNotEndTheProcess()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Ctor_OnUnsupportedDriver_ThrowsNotSupportedAndTheFinalizerDoesNotEndTheProcess);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        using (GpuKernelLoader.SimulateDriverStateForTests(CudaDriverState.Unsupported, SimulatedReason))
        {
            var thrown = TryCreate();

            Assert.Equal(SimulatedReason, thrown.Message);
            // The failed constructor leaves an object that nothing refers to. If the collection below finalizes it, it
            // does so while the driver is still unsupported; the object is not observable, so only a crash shows it
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Finalizer_CpuFallbackWorkspace_OnUnsupportedDriver_DoesNotEndTheProcess()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(Finalizer_CpuFallbackWorkspace_OnUnsupportedDriver_DoesNotEndTheProcess);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuWorkspaceTeardownTests), Name);
            return;
        }

        var workspace = CreateCpuWorkspace();

        using (GpuKernelLoader.SimulateDriverStateForTests(CudaDriverState.Unsupported, SimulatedReason))
        {
            // The finalizer thread does not have the ForceCpuFallback of the creating flow
            AssertFinalized(workspace);
        }
    }

    // The workspace of the caller is dropped by the callee, so that no local of the test keeps it alive
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateWorkspace() => new(new GpuWorkspace(Words), trackResurrection: true);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateIsolatedWorkspace() =>
        new(new GpuWorkspace(Words, useIsolatedContext: true), trackResurrection: true);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateCpuWorkspace()
    {
        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            return new WeakReference(new GpuWorkspace(Words), trackResurrection: true);
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static NotSupportedException TryCreate() =>
        Assert.Throws<NotSupportedException>(static () => new GpuWorkspace(Words));

    // Runs the finalizer of the workspace on the finalizer thread, and checks that it did run to its end
    private static void AssertFinalized(WeakReference workspace)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // A resurrection-tracking reference stays alive until the finalizer has returned
        Assert.False(workspace.IsAlive);
    }
}
