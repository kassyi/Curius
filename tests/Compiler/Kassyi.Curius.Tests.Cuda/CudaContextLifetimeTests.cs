#nullable enable
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// The lock and the closed mark of <see cref="CudaContextLifetime"/>, which the scopes and the releases rely on.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class CudaContextLifetimeTests
{
    private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(300);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Destroy_Twice_ThrowsCudaException()
    {
        // The second Destroy finds the context closed and refuses it, without a driver call on the destroyed handle.
        // mutant: CudaContextLifetime.cs:Close the `if (IsClosed)` check removed
        CudaCapability.EnsureGpuAvailable();
        var handle = CreateContext();

        var lifetime = CudaContextLifetime.Of(handle);
        Assert.Equal(CUresult.CudaSuccess, lifetime.Destroy());

        var error = Assert.Throws<CudaException>(() => lifetime.Destroy());
        Assert.Equal(CUresult.CudaErrorContextIsDestroyed, error.Result);
        Assert.True(lifetime.IsClosed);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Destroy_WhileThreadIsInsideTheLock_Waits()
    {
        // A thread that entered the lock to make the context current is not overtaken by the destruction: Destroy waits
        // for its Exit, and the entry that follows finds the context closed.
        // mutant: CudaContextLifetime.cs:Close `lock (_sync)` removed
        CudaCapability.EnsureGpuAvailable();
        var handle = CreateContext();
        var lifetime = CudaContextLifetime.Of(handle);
        using var entered = new ManualResetEventSlim();
        using var leave = new ManualResetEventSlim();
        var inside = Task.Run(() =>
        {
            Assert.True(lifetime.TryEnterToUse());
            entered.Set();
            leave.Wait();
            lifetime.Exit();
        });
        entered.Wait();

        var destroying = Task.Run(lifetime.Destroy);
        var destroyedWhileInside = destroying.Wait(HoldTime);
        leave.Set();
        inside.Wait();
        Assert.Equal(CUresult.CudaSuccess, destroying.Result);

        Assert.False(destroyedWhileInside, "Destroy returned while a thread was inside the lock.");
        Assert.True(lifetime.IsClosed);
        Assert.False(lifetime.TryEnterToUse());
        Assert.False(lifetime.TryEnter());
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DestroyContext_WithoutOpenScope_ClosesAndDestroysAtOnce()
    {
        // The table forgets the context only after cuCtxDestroy returned: a destroy that did not happen leaves it
        // there. The context is not asked after the destroy, as the driver does not define a call with its handle.
        // mutant: GpuKernelLoader.cs:DestroyContext `CudaException.ThrowIfError(lifetime.Destroy())` removed
        CudaCapability.EnsureGpuAvailable();
        var handle = CreateContext();
        var lifetime = CudaContextLifetime.Of(handle);
        Assert.Same(lifetime, CudaContextLifetime.Find(handle));

        GpuKernelLoader.DestroyContext(handle);

        Assert.True(lifetime.IsClosed);
        Assert.Null(CudaContextLifetime.Find(handle));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DestroyContext_ZeroHandle_LeavesNoLifetimeBehind()
    {
        // The zero handle means the current context of the calling thread to the driver, not one context. A lifetime
        // for it would be closed for good, and would stand for whichever context was current when it was made.
        // mutant: none; without the check for the zero handle, DestroyContext makes a lifetime for it and removes it
        // again after the driver refused the handle
        CudaCapability.EnsureGpuAvailable();
        var other = CreateContext();
        try
        {
            CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(other));

            // The driver refuses the zero handle, and the refusal reaches the caller as it is
            var refused = CudaDriverApi.cuCtxDestroy_v2(IntPtr.Zero);
            Assert.NotEqual(CUresult.CudaSuccess, refused);
            var error = Assert.Throws<CudaException>(() => GpuKernelLoader.DestroyContext(IntPtr.Zero));
            Assert.Equal(refused, error.Result);

            Assert.Null(CudaContextLifetime.Find(IntPtr.Zero));
            Assert.Null(CudaContextLifetime.Find(other));
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
            GpuKernelLoader.DestroyContext(other);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Of_ContextAtTheAddressOfADestroyedOne_GivesANewLifetime()
    {
        // The driver reuses addresses: a context that the user destroyed with cuCtxDestroy stays in the table, and the
        // new context at its address must not meet that instance nor keep its number. Skips when 50 contexts show no
        // reuse.
        // mutant: CudaContextLifetime.cs:TryEnter `IsTheContextOfTheDriver()` removed
        // mutant: CudaContextLifetime.cs:ReplaceWith the write of `_successor` removed
        CudaCapability.EnsureGpuAvailable();
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var handle = CreateContext();
            var old = CudaContextLifetime.Of(handle);
            CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(handle));

            var next = CreateContext();
            if (next != handle)
            {
                CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(next));
                continue;
            }

            var created = CudaContextLifetime.Of(next);
            try
            {
                Assert.NotSame(old, created);
                Assert.NotEqual(old.Id, created.Id);
                Assert.True(old.IsClosed);
                Assert.Same(created, old.FindOpen());
                Assert.Same(created, old.Confirm());
                Assert.False(created.IsClosed);
                Assert.True(created.TryEnter());
                created.Exit();
            }
            finally
            {
                created.Destroy();
            }

            Assert.Null(old.FindOpen());

            return;
        }

        Skip.If(true, "The driver did not give the address of a destroyed context to a new one in 50 attempts.");
    }

    private static IntPtr CreateContext()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out var context, 0, device));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
        return context;
    }
}
