#nullable enable
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// A context that <see cref="GpuKernelLoader.DestroyContext"/> destroyed is never passed to the driver again: the
/// driver gives the address of a destroyed context to a later one and ends the process when it is given a destroyed
/// handle.
/// </summary>
/// <remarks>
/// The tests that can end the process run in a child process.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ContextLifetimeTests
{
    private const int RaceRounds = 100;

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void DestroyContext_WhileScopeIsOpenOnOtherThread_KeepsThatThreadWorking()
    {
        // The other thread holds the context current when it is destroyed. It must not pass the destroyed handle to the
        // driver again: a launch in the shared context, which the scope falls back to, works, and closing the scope
        // leaves the thread as it was before.
        // mutant: GpuKernelLoader.cs:CudaContextScope.Default `active is { IsClosed: false }` -> `active is not null`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(DestroyContext_WhileScopeIsOpenOnOtherThread_KeepsThatThreadWorking);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        var shared = GpuKernelLoader.GlobalContext;
        var context = IsolatedContext.Create();
        var handle = context.Handle;
        using var opened = new ManualResetEventSlim();
        using var destroyed = new ManualResetEventSlim();
        var currentInsideSharedScope = IntPtr.Zero;
        var currentAfterScope = new IntPtr(-1);
        var worker = StartThread(() =>
        {
            using (new GpuKernelLoader.CudaContextScope(handle))
            {
                opened.Set();
                destroyed.Wait();
                AssertSharedContextWorks();
                currentInsideSharedScope = Current();
            }

            currentAfterScope = Current();
        });
        opened.Wait();
        context.Dispose();
        destroyed.Set();
        Join(worker);

        Assert.Equal(shared, currentInsideSharedScope);
        Assert.Equal(IntPtr.Zero, currentAfterScope);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ScopeAndDestroy_RacingOnTwoThreads_NeverSetADestroyedContext()
    {
        // One thread opens and closes scopes on a context while another destroys it. The check that the context is open
        // and the cuCtxSetCurrent that follows it exclude the destruction, so a scope either makes the context current
        // while it exists or stops at the exception. Without the lock, a scope can pass the destroyed handle to the
        // driver. The window is small: 900 rounds of the measurement never hit it, so the lock is also checked by
        // CudaContextLifetimeTests.Destroy_WhileThreadIsInsideTheLock_Waits.
        // mutant: CudaContextLifetime.cs:Close `lock (_sync)` removed
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(ScopeAndDestroy_RacingOnTwoThreads_NeverSetADestroyedContext);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        var random = new Random(Name.Length);
        var stops = 0;
        for (var round = 0; round < RaceRounds; round++)
        {
            var context = IsolatedContext.Create();
            var handle = context.Handle;
            using var go = new Barrier(2);
            var worker = StartThread(() =>
            {
                go.SignalAndWait();
                // Ends with the exception that the destruction brings, at the latest
                while (true)
                {
                    try
                    {
                        using (new GpuKernelLoader.CudaContextScope(handle))
                        {
                        }
                    }
                    catch (Exception ex) when (ex is ObjectDisposedException or CudaException)
                    {
                        Interlocked.Increment(ref stops);
                        break;
                    }
                }
            });
            go.SignalAndWait();
            Thread.SpinWait(random.Next(0, 20_000));
            context.Dispose();
            Join(worker);
        }

        Assert.Equal(RaceRounds, stops);
        AssertSharedContextWorks();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Release_WhenContextWasDestroyedDirectlyAndItsAddressReused_LeavesTheNewContextAlone()
    {
        // A context that the user destroyed with cuCtxDestroy, not through DestroyContext, is not closed. When the
        // driver gives its address to a new context, the release of a buffer of the old one asks the driver for the ID
        // of the context at the address and finds another one. Skips when 50 contexts show no reuse.
        // mutant: CudaContextLifetime.cs:TryEnter `IsTheContextOfTheDriver()` removed
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(Release_WhenContextWasDestroyedDirectlyAndItsAddressReused_LeavesTheNewContextAlone);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            var handle = CreateContext();
            GpuBuffer<int> buffer;
            using (new GpuKernelLoader.CudaContextScope(handle))
            {
                buffer = new GpuBuffer<int>(16);
                buffer.CopyToDevice(new int[16]);
            }

            CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(handle));
            var next = CreateContext();
            if (next != handle)
            {
                // The memory went with the context: nothing is left to release, and the finalizer must not ask
                GC.SuppressFinalize(buffer);
                CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(next));
                continue;
            }

            CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(next));
            CudaException.ThrowIfError(CudaDriverApi.cuMemAlloc_v2(out var memory, new IntPtr(4096)));
            CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(IntPtr.Zero));
            try
            {
                Assert.Null(Record.Exception(buffer.Dispose));

                CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(next));
                // The memory of the new context is still allocated: a release that reached it would have freed it
                Assert.Equal(CUresult.CudaSuccess, CudaDriverApi.cuMemFree_v2(memory));
            }
            finally
            {
                CudaDriverApi.cuCtxSetCurrent(IntPtr.Zero);
                CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(next));
            }

            return;
        }

        Skip.If(true, "The driver did not give the address of a destroyed context to a new one in 50 attempts.");
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Buffer_CreatedInScopeOnReusedAddress_IsReleasedInTheNewContext()
    {
        // The old context was destroyed with cuCtxDestroy and stays in the table, not closed. A scope on the new
        // context at its address may find that entry without asking the driver, but a buffer must not keep it: the
        // release of a buffer that holds the entry of the old context finds another ID and does nothing, and the memory
        // stays allocated. Skips when 50 contexts show no reuse.
        // mutant: GpuKernelLoader.cs:CudaContextScope.Lifetime `.Confirm()` removed
        // mutant: GpuKernelLoader.cs:CudaContextScope.Default `active?.FindOpen() ?? global` -> `global`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(Buffer_CreatedInScopeOnReusedAddress_IsReleasedInTheNewContext);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            var handle = CreateContext();
            using (new GpuKernelLoader.CudaContextScope(handle))
            {
            }

            CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(handle));
            var next = CreateContext();
            if (next != handle)
            {
                CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(next));
                continue;
            }

            GpuBuffer<int> buffer;
            using (new GpuKernelLoader.CudaContextScope(next))
            {
                buffer = new GpuBuffer<int>(16);

                // The first buffer made Curius see that the old context is gone. The scope is on the new one, so what
                // is created next must go there too, not to the shared context
                Assert.Equal(next, GpuKernelLoader.CudaContextScope.DefaultTarget);
                using (new GpuKernelLoader.CudaContextScope())
                {
                    Assert.Equal(next, Current());
                }
            }

            var pointer = buffer.DevicePointer;
            try
            {
                buffer.Dispose();

                // The memory is already freed: a second free is refused, and it succeeds when the release was skipped
                CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(next));
                var secondFree = CudaDriverApi.cuMemFree_v2(pointer);
                Assert.NotEqual(CUresult.CudaSuccess, secondFree);
            }
            finally
            {
                CudaDriverApi.cuCtxSetCurrent(IntPtr.Zero);
                GpuKernelLoader.DestroyContext(next);
            }

            return;
        }

        Skip.If(true, "The driver did not give the address of a destroyed context to a new one in 50 attempts.");
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ScopesClosedOutOfOrder_AfterDestroy_LeaveTheStackAsBefore()
    {
        // The inner scope saved the destroyed context as the one to restore. Closing it makes the shared context
        // current in its place, and the outer scope then restores the context it saved, which is none.
        // mutant: GpuKernelLoader.cs:CudaContextScope.RestorePrevious the
        // `CudaDriverApi.cuCtxSetCurrent(s_globalContext)` of the `!saved.TryEnterToUse()` block removed
        // mutant: GpuKernelLoader.cs:CudaContextScope.RestorePrevious `cuCtxSetCurrent(_prevContext)` before the
        // `return` removed
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(ScopesClosedOutOfOrder_AfterDestroy_LeaveTheStackAsBefore);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        var shared = GpuKernelLoader.GlobalContext;
        IntPtr afterInner = new(-1);
        IntPtr afterOuter = new(-1);
        RunOnOwnThread(() =>
        {
            var first = IsolatedContext.Create();
            var second = IsolatedContext.Create();
            var outer = new GpuKernelLoader.CudaContextScope(first.Handle);
            var inner = new GpuKernelLoader.CudaContextScope(second.Handle);
            first.Dispose();

            inner.Dispose();
            afterInner = Current();
            outer.Dispose();
            afterOuter = Current();
            second.Dispose();
        });

        Assert.Equal(shared, afterInner);
        Assert.Equal(IntPtr.Zero, afterOuter);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void DestroyContext_RacingWithTheFirstScopeOnTheContext_StopsTheOtherThread()
    {
        // No scope was opened on the context before, so the destruction is the first that Curius hears of it. A scope
        // that another thread opens at the same time must still find it closed; otherwise the thread goes on using the
        // destroyed context, and the next cuCtxSetCurrent ends the process.
        // mutant: GpuKernelLoader.cs:DestroyContext `context == IntPtr.Zero ||` ->
        // `CudaContextLifetime.Find(context) is null ||`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(DestroyContext_RacingWithTheFirstScopeOnTheContext_StopsTheOtherThread);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        for (var round = 0; round < RaceRounds; round++)
        {
            var context = IsolatedContext.Create();
            var handle = context.Handle;
            using var go = new Barrier(2);
            var worker = StartThread(() =>
            {
                go.SignalAndWait();
                // The cast picks the overload: a lambda that never returns also fits Func<Task>
                var failure = Record.Exception((Action)(() =>
                {
                    // Ends with the exception that the destruction brings, at the latest
                    while (true)
                    {
                        using (new GpuKernelLoader.CudaContextScope(handle))
                        {
                        }
                    }
                }));
                Assert.True(failure is ObjectDisposedException or CudaException, failure?.ToString());
            });
            go.SignalAndWait();
            context.Dispose();
            Join(worker);
        }

        AssertSharedContextWorks();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CopyToHost_WhenItsContextIsCurrentButDestroyedOnOtherThread_ThrowsObjectDisposed()
    {
        // The destroyed context is still the current one of the thread, so the copy opens its scope without passing the
        // handle to the driver. The closed mark must refuse the copy there too.
        // mutant: GpuKernelLoader.cs:CudaContextScope the `else if (target.IsClosed)` branch removed
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(CopyToHost_WhenItsContextIsCurrentButDestroyedOnOtherThread_ThrowsObjectDisposed);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        RunOnOwnThread(() =>
        {
            var context = IsolatedContext.Create();
            using (new GpuKernelLoader.CudaContextScope(context.Handle))
            {
                using var buffer = new GpuBuffer<int>(4);
                RunOnOwnThread(context.Dispose);

                Assert.Throws<ObjectDisposedException>(() => buffer.CopyToHost(new int[4]));
            }
        });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void DestroyContext_WhenOtherContextIsCurrentInsideItsScope_KeepsThatContextCurrent()
    {
        // A native call made another context current inside the scope. The context to destroy is not on the stack of
        // the thread any more, so its destruction must not replace the current one.
        // mutant: GpuKernelLoader.cs:LeaveBeforeDestroy `current != context.Handle` -> `false`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(DestroyContext_WhenOtherContextIsCurrentInsideItsScope_KeepsThatContextCurrent);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        RunOnOwnThread(() =>
        {
            var destroyed = IsolatedContext.Create();
            var other = IsolatedContext.Create();
            using (new GpuKernelLoader.CudaContextScope(destroyed.Handle))
            {
                CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(other.Handle));
                destroyed.Dispose();

                Assert.Equal(other.Handle, Current());
            }

            other.Dispose();
        });
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DestroyContext_RefusedByTheDriver_KeepsTheContextUsable()
    {
        // The driver does not destroy a primary context with cuCtxDestroy. Curius knows this one as the shared context
        // only after its own start, so the child process passes it before. The context must open again, and Curius
        // must still be able to start on it.
        // mutant: CudaContextLifetime.cs:Destroy `Volatile.Write(ref _closed, 0)` removed
        // mutant: CudaContextLifetime.cs:OfGlobal `{ _isGlobal: true }` -> `{ }`
        const string Name = nameof(DestroyContext_RefusedByTheDriver_KeepsTheContextUsable);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            CudaCapability.EnsureGpuAvailable();
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        CudaException.ThrowIfError(CudaDriverApi.cuInit(0));
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxRetain(out var primary, device));
        var lifetime = CudaContextLifetime.Of(primary);

        var error = Assert.Throws<CudaException>(() => GpuKernelLoader.DestroyContext(primary));

        Assert.Equal(CUresult.CudaErrorInvalidContext, error.Result);
        Assert.Same(lifetime, CudaContextLifetime.Find(primary));
        Assert.True(lifetime.TryEnter(), "The context stayed closed although the driver did not destroy it.");
        lifetime.Exit();

        AssertSharedContextWorks();
        Assert.NotSame(lifetime, CudaContextLifetime.Find(primary));
        CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxRelease_v2(device));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void DestroyContext_OfAContextThatWasCurrentBeforeTheScope_LeavesTheSharedOne()
    {
        // cuCtxCreate leaves its context current, and Curius hears of it only when a scope saves it. The scope must not
        // give the handle back to the driver when the context was destroyed inside it.
        // mutant: GpuKernelLoader.cs:CudaContextScope `OfPrevious(_prevContext)` -> `Find(_prevContext)`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(DestroyContext_OfAContextThatWasCurrentBeforeTheScope_LeavesTheSharedOne);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        var shared = GpuKernelLoader.GlobalContext;
        RunOnOwnThread(() =>
        {
            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
            CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out var context, 0, device));
            using (new GpuKernelLoader.CudaContextScope())
            {
                GpuKernelLoader.DestroyContext(context);
            }

            Assert.Equal(shared, Current());
            AssertSharedContextWorks();
        });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Of_WhileAnotherThreadDestroysTheContext_WaitsForTheDriver()
    {
        // The driver may give the address to a new context before the destruction has returned, so what is at the
        // address is known only afterwards. A blocked host function keeps cuCtxDestroy, which drains the streams, busy.
        // mutant: CudaContextLifetime.cs:TryOf `known.WaitForDestroy(); continue;` -> `lifetime = known; return ...`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(Of_WhileAnotherThreadDestroysTheContext_WaitsForTheDriver);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        var handle = CreateContext();
        var lifetime = CudaContextLifetime.Of(handle);
        using (new GpuKernelLoader.CudaContextScope(handle))
        {
            BlockNewStream();
        }

        var destroying = StartThread(() => GpuKernelLoader.DestroyContext(handle));
        SpinWait.SpinUntil(() => lifetime.IsClosed);
        CudaContextLifetime? found = null;
        var asking = StartThread(() => CudaContextLifetime.TryOf(handle, out found));

        var answeredWhileDestroying = asking.Thread.Join(TimeSpan.FromMilliseconds(300));
        s_unblock.Set();
        Join(destroying);
        Join(asking);

        Assert.False(answeredWhileDestroying, "The context was looked up while the driver was destroying it.");
        Assert.Null(found);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task WaitAsync_WhenThePrimaryContextIsReset_ThrowsToTheAwaiter()
    {
        // The watchdog finds the reset on a timer thread, where an exception that is not handed to the awaiter ends the
        // process. The stream is in a context of its own, which survives the reset. A blocked host function keeps it
        // from completing before the watchdog looks; the reset waits for that function, so it runs on another thread.
        // mutant: CudaStreamCompletionSource.cs:QueryStreamUnderBarrier `catch (Exception ex)` ->
        // `catch (CudaException ex)`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(WaitAsync_WhenThePrimaryContextIsReset_ThrowsToTheAwaiter);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        _ = GpuKernelLoader.GlobalContext;
        var handle = CreateContext();
        ValueTask pending;
        using (new GpuKernelLoader.CudaContextScope(handle))
        {
            pending = CudaStreamCompletion.WaitAsync(BlockNewStream());
        }

        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        var reset = StartThread(() => CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxReset_v2(device)));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await pending);
        s_unblock.Set();
        Join(reset);

        Assert.Contains("was reset", error.Message, StringComparison.Ordinal);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Copy_OfADeviceBufferInCpuFallbackMode_UsesItsContext()
    {
        // The buffer was created on the GPU and stays there. The mode of the thread decides where new work goes, not
        // where existing memory is.
        // mutant: GpuKernelLoader.cs:CudaContextScope `&& customLifetime is null` removed
        CudaCapability.EnsureGpuAvailable();
        RunOnOwnThread(() =>
        {
            int[] expected = [1, 2, 3, 4];
            var read = new int[4];
            using var buffer = new GpuBuffer<int>(4);
            GpuKernelLoader.ForceCpuFallback = true;
            try
            {
                buffer.CopyToDevice(expected);
                buffer.CopyToHost(read);
            }
            finally
            {
                GpuKernelLoader.ForceCpuFallback = false;
            }

            Assert.Equal(expected, read);
            Assert.Equal(IntPtr.Zero, Current());
        });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Scope_OnAThreadWhoseContextIsBeingDestroyed_DoesNotWait()
    {
        // cuCtxDestroy waits for the work of the context, and only the thread that still has the context current ends
        // that work, after it used the shared context. A scope that waited for the destruction would never return.
        // mutant: CudaContextLifetime.cs:OfPrevious `Find(handle) is { } known` ->
        // `Find(handle) is { IsClosed: false } known`, with `waitsForDestroy: true`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(Scope_OnAThreadWhoseContextIsBeingDestroyed_DoesNotWait);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        CudaContextLifetime? lifetime = null;
        using var blocked = new ManualResetEventSlim();
        using var closed = new ManualResetEventSlim();
        var owner = StartThread(() =>
        {
            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
            CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out var context, 0, device));
            lifetime = CudaContextLifetime.Of(context);
            BlockNewStream();
            blocked.Set();
            closed.Wait();
            AssertSharedContextWorks();
            s_unblock.Set();
        });
        SpinWait.SpinUntil(() => blocked.IsSet || !owner.Thread.IsAlive);
        if (!blocked.IsSet)
        {
            Join(owner);
        }

        Assert.NotNull(lifetime);
        var destroying = StartThread(() => GpuKernelLoader.DestroyContext(lifetime.Handle));
        SpinWait.SpinUntil(() => lifetime.IsClosed);
        closed.Set();

        // The bound is reached only when the test fails: the stream is then released from here
        var finished = owner.Thread.Join(TimeSpan.FromSeconds(20));
        s_unblock.Set();
        Join(owner);
        Join(destroying);

        Assert.True(finished, "The scope on the shared context waited for the destruction.");
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Copy_FirstMadeInCpuFallbackMode_LeavesNoSharedMemoryInTheContext()
    {
        // The first copy of the process allocates the staging buffer that all later copies share. It must not be memory
        // of the context of that copy, which is destroyed here, when the thread is in CPU fallback mode.
        // mutant: PinnedStagingBuffer.cs:Allocate `GlobalLifetime` -> `GlobalContext`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(Copy_FirstMadeInCpuFallbackMode_LeavesNoSharedMemoryInTheContext);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ContextLifetimeTests), Name);
            return;
        }

        var handle = CreateContext();
        using (new GpuKernelLoader.CudaContextScope(handle))
        {
            using var buffer = new GpuBuffer<int>(4);
            GpuKernelLoader.ForceCpuFallback = true;
            try
            {
                buffer.CopyToDevice([1, 2, 3, 4]);
            }
            finally
            {
                GpuKernelLoader.ForceCpuFallback = false;
            }
        }

        GpuKernelLoader.DestroyContext(handle);

        AssertSharedContextWorks();
    }

    // Each test that uses it runs in a child process of its own
    private static readonly ManualResetEventSlim s_unblock = new();

    [UnmanagedCallersOnly]
    private static void WaitForUnblock(IntPtr _) => s_unblock.Wait();

    // A stream of the current context with work that ends when s_unblock is set
    private static unsafe IntPtr BlockNewStream()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, 0));
        delegate* unmanaged<IntPtr, void> callback = &WaitForUnblock;
        CudaException.ThrowIfError(CudaDriverApi.cuLaunchHostFunc(stream, (IntPtr)callback, IntPtr.Zero));
        return stream;
    }

    private static IntPtr Current()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out var context));
        return context;
    }

    // A context that no thread has current, like the one of an isolated workspace
    private static IntPtr CreateContext()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out var context, 0, device));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
        return context;
    }

    private static void AssertSharedContextWorks() =>
        CudaTestEnvironment.InContext(static () =>
        {
            int[] expected = [1, 2, 3, 4];
            using var buffer = new GpuBuffer<int>(4);
            buffer.CopyToDevice(expected);
            var read = new int[4];
            buffer.CopyToHost(read);
            Assert.Equal(expected, read);
        });

    // The failure of the thread is rethrown by Join: an assertion in the thread would end the process otherwise
    private static (Thread Thread, StrongBox<ExceptionDispatchInfo?> Error) StartThread(Action action)
    {
        var error = new StrongBox<ExceptionDispatchInfo?>();
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error.Value = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.Start();
        return (thread, error);
    }

    private static void Join((Thread Thread, StrongBox<ExceptionDispatchInfo?> Error) worker)
    {
        worker.Thread.Join();
        worker.Error.Value?.Throw();
    }

    // The context stack is per thread: a thread of its own keeps the stack of the test thread out of the test
    private static void RunOnOwnThread(Action action) => Join(StartThread(action));
}
