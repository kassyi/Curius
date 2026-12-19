using System.Runtime.ExceptionServices;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

[TestTarget(ExecutionTarget.GpuExecution)]
public class GpuBigIntContextTests
{
    [SkippableFact]
    public void Dispose_CalledMultipleTimes_DoesNotThrow()
    {
        CudaCapability.EnsureGpuAvailable();
        // Arrange
        var context = new GpuWorkspace(1024, GpuExecutionEngine.CuriusAot);

        // Act & Assert
        var exception = Record.Exception(() =>
        {
            context.Dispose();
            context.Dispose(); // Multiple calls
        });

        Assert.Null(exception);
    }

    [SkippableFact]
    public void Finalize_ContextDroppedWithoutExplicitDispose_DoesNotCrashProcess()
    {
        CudaCapability.EnsureGpuAvailable();
        // Arrange & Act
        WeakReference weakRef = CreateAndDropContext();

        // Force Garbage Collection and Finalizers
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Assert
        Assert.False(weakRef.IsAlive, "Context should have been collected.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference CreateAndDropContext()
    {
        var context = new GpuWorkspace(1024, GpuExecutionEngine.CuriusAot);
        return new WeakReference(context);
    }

    [SkippableFact]
    public void Dispose_WithCuriusAotEngine_PreservesSharedProviderCaches()
    {
        CudaCapability.EnsureGpuAvailable();
        // Arrange
        const int TransformLength = 64;
        using var context = new GpuWorkspace(1024, GpuExecutionEngine.CuriusAot);
        var advancedMath = CuriusKernelProvider.Instance.KernelAdvancedMath;

        // Populate the shared twiddle cache through the first workspace
        var cached = advancedMath.Twiddles.GetOrCreate(
            context, TransformLength, NttWorkspaceBuffers.MegaKernelResidueCount32);

        // Act
        context.Dispose();

        // Assert - Shared provider caches must not be cleared on individual context disposal
        using var next = new GpuWorkspace(1024, GpuExecutionEngine.CuriusAot);
        Assert.Same(
            cached,
            advancedMath.Twiddles.GetOrCreate(
                next, TransformLength, NttWorkspaceBuffers.MegaKernelResidueCount32));
    }

    [SkippableFact]
    public void Dispose_ParallelContextInstances_PreservesCacheIntegrity()
    {
        CudaCapability.EnsureGpuAvailable();
        const int ParallelIterations = 8;
        var threadAllocatedWords = new long[ParallelIterations];

        Parallel.For(0, ParallelIterations, i =>
        {
            using var scope = new GpuKernelLoader.CudaContextScope();
            using var ctx = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
            using var temp1 = ctx.RentTemp(16);
            using var temp2 = ctx.RentTemp(32);
            threadAllocatedWords[i] = temp1.NumWords + temp2.NumWords;
        });

        Assert.All(threadAllocatedWords, static words => Assert.Equal(48, words));

        // Verify that workspace allocation and caches remain uncorrupted after concurrent disposals
        using var verifyCtx = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        using var verifyTemp = verifyCtx.RentTemp(64);
        Assert.Equal(64, verifyTemp.NumWords);
    }

    [SkippableFact]
    public void Dispose_TrackedResourceThrows_ThrowsAggregateException()
    {
        CudaCapability.EnsureGpuAvailable();
        // Arrange
        var context = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        var expectedEx1 = new InvalidOperationException("Resource 1 failed to dispose.");
        var expectedEx2 = new InvalidOperationException("Resource 2 failed to dispose.");

        context.Track(new ThrowingDisposable(expectedEx1));
        context.Track(new ThrowingDisposable(expectedEx2));

        // Act & Assert
        var aggEx = Assert.Throws<AggregateException>(() => context.Dispose());
        Assert.Contains(expectedEx1, aggEx.InnerExceptions);
        Assert.Contains(expectedEx2, aggEx.InnerExceptions);
    }

    // ---- Workspace lifetime (#598 stage 2b) ----

    private const long MiB = 1024 * 1024;

    [Fact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void CpuFallback_DeviceSmCountIsOne()
    {
        // Under the CPU fallback no stream is created and the workspace reports one multiprocessor.
        // mutant: GpuWorkspace.cs:GpuWorkspace `DeviceSmCount = 1` removed
        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            var workspace = new GpuWorkspace(4);
            Assert.Equal((1, IntPtr.Zero), (workspace.DeviceSmCount, workspace.Stream));
            workspace.Dispose();
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    public void DeviceSmCount_MatchesDriverAttribute()
    {
        // The workspace reports the multiprocessor count of the device (the fallback 16 only when the query fails).
        // On a GPU with exactly 16 multiprocessors this check cannot tell the two apart.
        // mutant: GpuWorkspace.cs:GpuWorkspace `smCount > 0 ? smCount : 16` -> `false ? smCount : 16` / `smCount < 0`
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetDevice(out var device));
        CudaException.ThrowIfError(
            CudaDriverApi.cuDeviceGetAttribute(out var smCount, CudaDriverApi.CuDeviceAttribute.MultiprocessorCount, device)
        );

        using var workspace = new GpuWorkspace(4);
        Assert.Equal(smCount, workspace.DeviceSmCount);
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void DisposeUnmanaged_DoesNotThrowFromTrackedResources()
    {
        // Dispose(false) runs on the finalizer thread, so it must not throw even when a tracked resource does.
        // mutant: GpuWorkspace.cs:DisposeCore `disposing ? [] : null` -> `[]` (the errors are collected and thrown)
        CudaCapability.EnsureGpuAvailable();
        var workspace = new UnmanagedDisposeWorkspace();
        workspace.Track(new ThrowingDisposable(new InvalidOperationException("tracked resource failed")));

        var error = Record.Exception(workspace.DisposeUnmanaged);

        Assert.Null(error);
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    public void Finalizer_CallsDisposeWithFalse()
    {
        // The finalizer releases the workspace through Dispose(false).
        // mutant: GpuWorkspace.cs:GpuWorkspace `Dispose(false)` -> `Dispose(true)` / call removed
        CudaCapability.EnsureGpuAvailable();
        FinalizerProbeWorkspace.Reset();
        CreateAndDropProbe();

        for (var attempt = 0; attempt < 10 && FinalizerProbeWorkspace.DisposingArgument == FinalizerProbeWorkspace.NotCalled; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.Equal(FinalizerProbeWorkspace.CalledWithFalse, FinalizerProbeWorkspace.DisposingArgument);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
#pragma warning disable CURI0067 // The finalizer is what this test checks
    private static void CreateAndDropProbe() => _ = new FinalizerProbeWorkspace();
#pragma warning restore CURI0067

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    public void IsolatedContext_Dispose_ReleasesContextMemory()
    {
        // A workspace with its own context destroys that context (and its stream) on Dispose.
        // One context takes some hundred MiB, so three leaked contexts stand out.
        // mutant: GpuWorkspace.cs:DestroyIsolatedContext `GpuKernelLoader.DestroyContext(IsolatedContext.Handle)`
        // removed
        CudaCapability.EnsureGpuAvailable();
        AssertReleasesDeviceMemory(128 * MiB, static () =>
        {
            for (var i = 0; i < 3; i++)
            {
                var workspace = new GpuWorkspace(4, useIsolatedContext: true);
                workspace.Dispose();
            }
        });
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedContext_DisposeTwice_DoesNotThrow()
    {
        // The second Dispose returns at once. Running the teardown again would destroy the already destroyed context.
        // mutant: GpuWorkspace.cs:DisposeCore `return` removed
        CudaCapability.EnsureGpuAvailable();
        Exception error = null;
        var thread = new Thread(() => error = Record.Exception(() =>
        {
            var workspace = new GpuWorkspace(4, useIsolatedContext: true);
            workspace.Dispose();
            workspace.Dispose();
        }));
        thread.Start();
        thread.Join();

        Assert.Null(error);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    public void IsolatedContext_Constructor_KeepsTheCurrentContext(bool insideSharedScope)
    {
        // Creating the context of an isolated workspace pushes it on the context stack of the creating thread; the
        // constructor pops it, so that the caller's current context is the one it was before.
        // mutant: GpuWorkspace.cs:CreateIsolatedContext `cuCtxPopCurrent_v2` removed
        CudaCapability.EnsureGpuAvailable();
        RunOnOwnThread(() =>
        {
            if (insideSharedScope)
            {
                using var scope = new GpuKernelLoader.CudaContextScope();
                AssertConstructorKeepsTheCurrentContext();
            }
            else
            {
                AssertConstructorKeepsTheCurrentContext();
            }
        });
    }

    private static void AssertConstructorKeepsTheCurrentContext()
    {
        var before = CurrentContext();
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);

        var after = CurrentContext();

        Assert.Equal(before, after);
        Assert.NotEqual(workspace.IsolatedContext.Handle, after);
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedContext_Dispose_KeepsTheContextBelow()
    {
        // With the stack GLOBAL > X on the thread, creating and disposing an isolated workspace leaves both. Two
        // guards keep X: the destroy comes after the scope of Dispose, and DestroyContext leaves a scope that holds
        // the context. Each alone is enough, so the test turns red only when both are gone.
        // mutant: GpuWorkspace.cs:DisposeCore `DestroyIsolatedContext(exceptions)` moved into the open scope, together
        // with src/Runtime/Kassyi.Curius.Runtime/Aot/GpuKernelLoader.cs:DestroyContext
        // `CudaContextScope.LeaveBeforeDestroy(context)` removed
        CudaCapability.EnsureGpuAvailable();
        RunOnOwnThread(() =>
        {
            var below = CreateContextOffTheStack();
            try
            {
                var shared = GpuKernelLoader.GlobalContext;
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(below));
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(shared));

                var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
                workspace.Dispose();

                Assert.Equal([shared, below], DrainContextStack());
            }
            finally
            {
                GpuKernelLoader.DestroyContext(below);
            }
        });
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedContext_DisposedInsideItsActivation_KeepsStackAndDefaultContext()
    {
        // Dispose inside ActivateContext() destroys the context the open scope has made current. The scope must not
        // keep the destroyed context as the default one of the thread (a shared workspace made inside it would fail
        // with error 709, the context is destroyed), and closing it must not replace the context below the current one.
        // Runs in a child process: without the fix the thread keeps a destroyed context as its default, which can end
        // the process.
        // mutant: src/Runtime/Kassyi.Curius.Runtime/Aot/GpuKernelLoader.cs:DestroyContext
        // `CudaContextScope.LeaveBeforeDestroy(context)` removed
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(IsolatedContext_DisposedInsideItsActivation_KeepsStackAndDefaultContext);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuBigIntContextTests), Name);
            return;
        }

        RunOnOwnThread(() =>
        {
            var below = CreateContextOffTheStack();
            try
            {
                var shared = GpuKernelLoader.GlobalContext;
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(below));
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(shared));

                var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
                var activation = workspace.ActivateContext();
                try
                {
                    workspace.Dispose();

                    using var sharedWorkspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
                    using var two = GpuBigUInt.FromBigInteger(sharedWorkspace, 2, 4);
                    using var three = GpuBigUInt.FromBigInteger(sharedWorkspace, 3, 4);
                    using var sum = new GpuBigUInt(sharedWorkspace, 4);
                    GpuBigIntMath.Add(two, three, sum);
                    Assert.Equal(5, sum.ToBigInteger());
                }
                finally
                {
                    activation.Dispose();
                }

                Assert.Equal([shared, below], DrainContextStack());
            }
            finally
            {
                GpuKernelLoader.DestroyContext(below);
            }
        });
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedContext_DisposedInsideTwoNestedActivations_KeepsStackAndDefaultContext()
    {
        // The inner scope closes after the destroy too: it must not write the destroyed context back as the default of
        // the thread, or a shared workspace made in the outer activation fails and the outer scope later makes the
        // destroyed context current. Runs in a child process: without the fix the thread keeps a destroyed context as
        // its default, which can end the process.
        // mutant: src/Runtime/Kassyi.Curius.Runtime/Aot/GpuKernelLoader.cs:Default
        // `active is { IsClosed: false }` -> `active is { }`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(IsolatedContext_DisposedInsideTwoNestedActivations_KeepsStackAndDefaultContext);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuBigIntContextTests), Name);
            return;
        }

        RunOnOwnThread(() =>
        {
            var below = CreateContextOffTheStack();
            try
            {
                var shared = GpuKernelLoader.GlobalContext;
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(below));
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(shared));

                var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
                var outer = workspace.ActivateContext();
                try
                {
                    var inner = workspace.ActivateContext();
                    workspace.Dispose();
                    inner.Dispose();

                    using var sharedWorkspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
                    using var two = GpuBigUInt.FromBigInteger(sharedWorkspace, 2, 4);
                    using var three = GpuBigUInt.FromBigInteger(sharedWorkspace, 3, 4);
                    using var sum = new GpuBigUInt(sharedWorkspace, 4);
                    GpuBigIntMath.Add(two, three, sum);
                    Assert.Equal(5, sum.ToBigInteger());
                }
                finally
                {
                    outer.Dispose();
                }

                Assert.Equal([shared, below], DrainContextStack());
            }
            finally
            {
                GpuKernelLoader.DestroyContext(below);
            }
        });
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void NestedScope_ItsContextDestroyedInside_RestoresTheContextCurrentBeforeIt()
    {
        // outer(A), a native call makes X current, inner(A) saves X, DestroyContext(A) makes the shared context
        // current, and closing inner must put X back: the destroyed A is the only context it may skip.
        // mutant: src/Runtime/Kassyi.Curius.Runtime/Aot/GpuKernelLoader.cs:RestorePrevious
        // `cuCtxSetCurrent(_prevContext)` of the `_prevLifetime is not { } saved` block removed
        CudaCapability.EnsureGpuAvailable();
        _ = GpuKernelLoader.GlobalContext;
        RunOnOwnThread(() =>
        {
            var contextA = CreateContextOffTheStack();
            var contextX = CreateContextOffTheStack();
            try
            {
                var outer = new GpuKernelLoader.CudaContextScope(contextA);
                try
                {
                    CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(contextX));
                    var inner = new GpuKernelLoader.CudaContextScope(contextA);
                    GpuKernelLoader.DestroyContext(contextA);
                    inner.Dispose();

                    Assert.Equal(contextX, CurrentContext());
                }
                finally
                {
                    outer.Dispose();
                }
            }
            finally
            {
                GpuKernelLoader.DestroyContext(contextX);
            }
        });
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedContext_DisposedInsideActivationOfAnother_ClosesBothScopes()
    {
        // The inner scope saved the context of the outer one as the context to restore, and the outer workspace is
        // disposed before the inner scope closes. Closing the inner scope must not make the destroyed context current:
        // the driver accepts it and ends the process at the call that follows. Runs in a child process for that reason.
        // mutant: src/Runtime/Kassyi.Curius.Runtime/Aot/GpuKernelLoader.cs:RestorePrevious
        // `cuCtxSetCurrent(s_globalContext)` of the `!saved.TryEnterToUse()` block removed
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(IsolatedContext_DisposedInsideActivationOfAnother_ClosesBothScopes);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuBigIntContextTests), Name);
            return;
        }

        RunOnOwnThread(() =>
        {
            var below = CreateContextOffTheStack();
            try
            {
                var shared = GpuKernelLoader.GlobalContext;
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(below));
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(shared));

                var first = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
                var second = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
                var outer = first.ActivateContext();
                var inner = second.ActivateContext();

                first.Dispose();
                inner.Dispose();

                // The thread is not left on the destroyed context: a shared workspace made now works
                Assert.Equal(shared, CurrentContext());
                AssertSharedWorkspaceAdds();
                outer.Dispose();

                AssertSharedWorkspaceAdds();
                second.Dispose();
                Assert.Equal([shared, below], DrainContextStack());
            }
            finally
            {
                GpuKernelLoader.DestroyContext(below);
            }
        });
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedContext_DisposedOnAnotherThreadInsideItsActivation_ThreadKeepsWorking()
    {
        // The thread that holds the activation open keeps working when another thread disposes the workspace: its
        // default context is the shared one from then on, and closing the activation leaves the thread without a
        // current context, as it was before. Runs in a child process: the thread used to pass the destroyed handle to
        // the driver.
        // mutant: src/Runtime/Kassyi.Curius.Runtime/Aot/GpuKernelLoader.cs:Default
        // `active is { IsClosed: false }` -> `active is { }`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(IsolatedContext_DisposedOnAnotherThreadInsideItsActivation_ThreadKeepsWorking);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuBigIntContextTests), Name);
            return;
        }

        RunOnOwnThread(() =>
        {
            var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
            var activation = workspace.ActivateContext();
            RunOnOwnThread(workspace.Dispose);

            AssertSharedWorkspaceAdds();
            activation.Dispose();

            AssertSharedWorkspaceAdds();
            Assert.Equal(IntPtr.Zero, CurrentContext());
        });
    }

    // A shared workspace computes 2 + 3 in the context that is the default of the calling thread
    private static void AssertSharedWorkspaceAdds()
    {
        using var sharedWorkspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
        using var two = GpuBigUInt.FromBigInteger(sharedWorkspace, 2, 4);
        using var three = GpuBigUInt.FromBigInteger(sharedWorkspace, 3, 4);
        using var sum = new GpuBigUInt(sharedWorkspace, 4);
        GpuBigIntMath.Add(two, three, sum);
        Assert.Equal(5, sum.ToBigInteger());
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void DestroyContext_ZeroHandle_LeavesTheContextStackAlone()
    {
        // No scope holds the zero handle, although the default context of a thread outside every scope is zero too.
        // The driver refuses to destroy it, and the stack of the thread stays as it was.
        // mutant: none; a context has no lifetime object that the zero handle could match, as the handle did before
        CudaCapability.EnsureGpuAvailable();
        _ = GpuKernelLoader.GlobalContext;
        RunOnOwnThread(() =>
        {
            var other = CreateContextOffTheStack();
            try
            {
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(other));
                Assert.Throws<CudaException>(() => GpuKernelLoader.DestroyContext(IntPtr.Zero));
                Assert.Equal([other], DrainContextStack());

                Assert.Throws<CudaException>(() => GpuKernelLoader.DestroyContext(IntPtr.Zero));
                Assert.Empty(DrainContextStack());
            }
            finally
            {
                GpuKernelLoader.DestroyContext(other);
            }
        });
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void IsolatedContext_DisposedOnAnotherThread_CreatingThreadStillWorks()
    {
        // The creating thread must not keep the context as its current one: after another thread destroys it, the
        // creating thread would call the driver with a destroyed handle, which ends the process. Runs in a child
        // process for that reason.
        // mutant: GpuWorkspace.cs:CreateIsolatedContext `cuCtxPopCurrent_v2` removed
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(IsolatedContext_DisposedOnAnotherThread_CreatingThreadStillWorks);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(GpuBigIntContextTests), Name);
            return;
        }

        RunOnOwnThread(() =>
        {
            var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
            RunOnOwnThread(workspace.Dispose);

            using var sharedWorkspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
            using var left = GpuBigUInt.FromBigInteger(sharedWorkspace, 12345, 4);
            using var right = GpuBigUInt.FromBigInteger(sharedWorkspace, 6789, 4);
            using var product = new GpuBigUInt(sharedWorkspace, 8);
            GpuBigIntMath.Mul(left, right, product);
            Assert.Equal(12345 * 6789, product.ToBigInteger());
        });
    }

    private static IntPtr CurrentContext()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out var context));
        return context;
    }

    // A context that no thread has current, like the one of an isolated workspace after its constructor
    private static IntPtr CreateContextOffTheStack()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out var context, 0, device));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
        return context;
    }

    // Pops the context stack of this thread empty; returns the contexts from the top down
    private static IntPtr[] DrainContextStack()
    {
        var seen = new List<IntPtr>();
        for (var current = CurrentContext(); current != IntPtr.Zero; current = CurrentContext())
        {
            seen.Add(current);
            CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
        }

        return [.. seen];
    }

    // The context stack is per thread: a thread of its own keeps the stack of the test thread out of the test, and the
    // stack is emptied when the action ends so that no context stays current on a thread of the pool
    private static void RunOnOwnThread(Action action)
    {
        Exception error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                DrainContextStack();
            }
        });
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_ManagerFailure_SurfacesAsAggregate()
    {
        // A failure while the memory manager frees its buffers is reported by Dispose, not dropped.
        // The buffer is freed behind the manager's back, so the manager's own free fails.
        // mutant: GpuWorkspace.cs:DisposeMember `exceptions?.Add(ex)` removed (in DisposeMember)
        CudaCapability.EnsureGpuAvailable();
        var workspace = new GpuWorkspace(4);
        GpuBigUInt value;
        using (new GpuKernelLoader.CudaContextScope())
        {
            value = new GpuBigUInt(workspace, 1024);
            workspace.Provider.FreeMemory(value.DevicePointer);
        }

        using (value)
        {
            Assert.Throws<AggregateException>(workspace.Dispose);
        }
    }

    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_AfterAnInvalidatedUserCapture_KeepsTheOriginalException()
    {
        // A wait of the user inside a capture on the workspace stream invalidates the capture and throws.
        // Disposing the workspace in the unwinding using must not replace that exception with the error of ending the
        // abandoned capture.
        // mutant: StreamCaptures.cs EndLeaked throws the result of cuStreamEndCapture also for an Invalidated
        // status
        CudaCapability.EnsureGpuAvailable();
        var raised = Record.Exception(() =>
        {
            using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
            workspace.Provider.BeginCapture(workspace.Stream);
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(workspace.Stream));
        });

        var cuda = Assert.IsType<CudaException>(raised);
        Assert.NotEqual(CUresult.CudaErrorStreamCaptureInvalidated, cuda.Result);
    }

    /// <summary>
    /// Runs <paramref name="action"/> and checks that the free device memory comes back to within
    /// <paramref name="tolerance"/> bytes. Other processes share the GPU, so a disturbed measurement is retried;
    /// a real leak fails every attempt.
    /// </summary>
    private static void AssertReleasesDeviceMemory(long tolerance, Action action)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        long lost = 0;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuCtxSynchronize());
            CudaException.ThrowIfError(CudaDriverApi.cuMemGetInfo_v2(out var freeBefore, out _));
            action();
            CudaException.ThrowIfError(CudaDriverApi.cuCtxSynchronize());
            CudaException.ThrowIfError(CudaDriverApi.cuMemGetInfo_v2(out var freeAfter, out _));
            lost = (long)freeBefore - (long)freeAfter;
            if (lost < tolerance)
            {
                return;
            }
        }

        Assert.Fail($"Device memory not released: {lost / MiB} MiB less free after the workspace was disposed (tolerance {tolerance / MiB} MiB).");
    }

    private sealed class ThrowingDisposable(Exception exceptionToThrow) : IDisposable
    {
        public void Dispose() => throw exceptionToThrow;
    }

    private sealed class UnmanagedDisposeWorkspace() : GpuWorkspace(4)
    {
        public void DisposeUnmanaged() => Dispose(false);
    }

    private sealed class FinalizerProbeWorkspace() : GpuWorkspace(4)
    {
        public const int NotCalled = -1;
        public const int CalledWithFalse = 0;
        public const int CalledWithTrue = 1;

        private static int s_disposingArgument = NotCalled;

        public static int DisposingArgument => Volatile.Read(ref s_disposingArgument);

        public static void Reset() => Volatile.Write(ref s_disposingArgument, NotCalled);

        protected override void Dispose(bool disposing)
        {
            Volatile.Write(ref s_disposingArgument, disposing ? CalledWithTrue : CalledWithFalse);
            base.Dispose(disposing);
        }
    }
}
