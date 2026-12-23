using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// <see cref="GpuKernelLoader.TryEnterForTeardown"/> reports as a result what <c>new CudaContextScope</c> throws, so that
/// the code that releases device objects (a finalizer, a failed constructor) never throws for a state it can name.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class TeardownEntryTests
{
    private const string SimulatedReason = "Simulated unsupported driver.";

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TryEnterForTeardown_UsableDriver_MakesTheGlobalContextCurrent()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");

        var entry = GpuKernelLoader.TryEnterForTeardown(IntPtr.Zero, out var scope, out var failure);

        try
        {
            Assert.Equal(TeardownEntry.Entered, entry);
            Assert.Null(failure);
            CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out var current));
            Assert.Equal(GpuKernelLoader.GlobalContext, current);
        }
        finally
        {
            scope.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TryEnterForTeardown_ThreadOnTheCpu_EntersNothingAndReportsNoFailure()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");

        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            var entry = GpuKernelLoader.TryEnterForTeardown(IntPtr.Zero, out _, out var failure);

            Assert.Equal(TeardownEntry.CpuFallback, entry);
            Assert.Null(failure);
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void TryEnterForTeardown_UnsupportedDriver_ReturnsTheDriverMessage()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(TryEnterForTeardown_UnsupportedDriver_ReturnsTheDriverMessage);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(TeardownEntryTests), Name);
            return;
        }

        using (GpuKernelLoader.SimulateDriverStateForTests(CudaDriverState.Unsupported, SimulatedReason))
        {
            var entry = GpuKernelLoader.TryEnterForTeardown(IntPtr.Zero, out _, out var failure);

            Assert.Equal(TeardownEntry.UnsupportedDriver, entry);
            var unsupported = Assert.IsType<NotSupportedException>(failure);
            Assert.Equal(SimulatedReason, unsupported.Message);
        }

        // The simulation ends with its scope
        var after = GpuKernelLoader.TryEnterForTeardown(IntPtr.Zero, out var scope, out _);
        scope.Dispose();
        Assert.Equal(TeardownEntry.Entered, after);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void TryEnterForTeardown_AfterPrimaryContextReset_ReturnsTheResetError()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(TryEnterForTeardown_AfterPrimaryContextReset_ReturnsTheResetError);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(TeardownEntryTests), Name);
            return;
        }

        PrimaryContextReset.Run();

        var entry = GpuKernelLoader.TryEnterForTeardown(IntPtr.Zero, out _, out var failure);

        Assert.Equal(TeardownEntry.GlobalContextReset, entry);
        var reset = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("was reset", reset.Message, StringComparison.Ordinal);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void TryEnterForTeardown_IsolatedContextAfterPrimaryContextReset_ReturnsTheResetError()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(TryEnterForTeardown_IsolatedContextAfterPrimaryContextReset_ReturnsTheResetError);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(TeardownEntryTests), Name);
            return;
        }

        // The context survives the reset, but whatever the teardown of an object in it reads from the global context
        // does not
        using var isolated = IsolatedContext.Create();
        PrimaryContextReset.Run();

        var entry = GpuKernelLoader.TryEnterForTeardown(isolated.Handle, out _, out var failure);

        Assert.Equal(TeardownEntry.GlobalContextReset, entry);
        var reset = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("was reset", reset.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void SimulateDriverStateForTests_OutsideAnIsolatedProcess_Throws()
    {
        // This test host is no child of IsolatedTestProcess: the process-wide state stays as it is
        Assert.Throws<InvalidOperationException>(static () =>
            GpuKernelLoader.SimulateDriverStateForTests(CudaDriverState.Unsupported, SimulatedReason));
    }
}
