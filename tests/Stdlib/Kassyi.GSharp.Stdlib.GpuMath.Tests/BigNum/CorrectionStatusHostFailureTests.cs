namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1):
// - A failure that the host reports after a read began is thrown by a read that began after it, never by the earlier
//   read, so the failing call's own read is the one that throws.
// - A failure is thrown once and described by its own code, also when two reads end at the same time.
// - A device failure after a host failure is described by the device's code.
// The host failure is reported straight on the status, as the host levels of the inverse square root ladder do.
public class CorrectionStatusHostFailureTests : IDisposable
{
    private const uint LadderCode = GpuBigIntDivRemKernels.InverseSqrtLadderResidualOutOfRange;
    private const string LadderName = "ApproximateInverseSqrt";

    private readonly GpuKernelLoader.CudaContextScope _scope;

    public CorrectionStatusHostFailureTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _scope = new GpuKernelLoader.CudaContextScope();
    }

    public void Dispose()
    {
        _scope.Dispose();
    }

    // A read that began before the failure waits and ends after it. The failure belongs to the call that reported it,
    // so only the read that began after it throws.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void HostFailure_ReportedAfterAReadBegan_IsThrownByTheLaterRead()
    {
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.GSharpAot);
        var status = workspace.CorrectionStatus ?? throw new InvalidOperationException("The workspace has no status.");

        status.MarkPending();
        var earlier = status.BeginRead();
        Assert.NotNull(earlier);
        status.ReportHostFailure(LadderCode);
        var own = status.BeginRead();
        Assert.NotNull(own);
        CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(workspace.Stream));

        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/GpuCorrectionStatus.cs:BeginRead
        //         `var hostFailures = Volatile.Read(ref _hostFailures);` -> `var hostFailures = 0;` (nothing captured)
        // input: this test (the failing call's own read does not throw)
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/GpuCorrectionStatus.cs:EndRead
        //         `_owner.EndRead(_hostFailures, _hostFailureCode)` -> `_owner.EndRead(Volatile.Read(ref
        //         _owner._hostFailures), _hostFailureCode)` (the count is taken when the read ends)
        // input: this test (the earlier read throws)
        earlier?.EndRead();
        var error = Assert.Throws<InvalidOperationException>(() => own?.EndRead());
        Assert.Contains(LadderName, error.Message);
    }

    // Two reads of one stream end at the same time over one failure: exactly one of them throws, and it names the
    // operation that failed, whichever of the two wins.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void HostFailure_TwoReadsEndingTogether_ThrowOnceAndNameTheOperation()
    {
        const int Rounds = 4000;
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.GSharpAot);
        var status = workspace.CorrectionStatus ?? throw new InvalidOperationException("The workspace has no status.");
        using var barrier = new Barrier(2);
        var wrongCode = 0;
        var thrown = 0;

        void End(Action endRead)
        {
            barrier.SignalAndWait();
            try
            {
                endRead();
            }
            catch (InvalidOperationException e)
            {
                Interlocked.Increment(ref thrown);
                if (!e.Message.Contains(LadderName, StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref wrongCode);
                }
            }
        }

        for (var round = 0; round < Rounds; round++)
        {
            status.ReportHostFailure(LadderCode);
            var first = status.BeginRead();

            // A kernel launched after the first read began marks the status again, so a second read copies too.
            status.MarkPending();
            var second = status.BeginRead();
            Assert.NotNull(first);
            Assert.NotNull(second);
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(workspace.Stream));

            var other = Task.Run(() => End(() => second?.EndRead()));
            End(() => first?.EndRead());
            other.Wait();
        }

        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/GpuCorrectionStatus.cs:EndRead
        //         `Describe(hostGrew ? hostCode : deviceCode)` -> `Describe(deviceCode)` (the device's code)
        // input: this test (every report names an unknown operation)
        Assert.Equal(Rounds, thrown);
        Assert.Equal(0, wrongCode);
    }

    // A device failure that follows a host failure is described by the device's code, not by the code of the host
    // failure that was reported before.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void DeviceFailure_AfterAHostFailure_IsDescribedByTheDeviceCode()
    {
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.GSharpAot);
        var status = workspace.CorrectionStatus ?? throw new InvalidOperationException("The workspace has no status.");

        status.ReportHostFailure(LadderCode);
        var first = Assert.Throws<InvalidOperationException>(
            () => workspace.Provider.SynchronizeStream(workspace.Stream));
        Assert.Contains(LadderName, first.Message);

        workspace.Provider.WriteWord(status.DevicePointer, 0, 1u, workspace.Stream);
        workspace.Provider.WriteWord(status.DevicePointer, 1, GpuBigIntDivRemKernels.InverseSqrtCorrectionFailed,
            workspace.Stream);
        status.MarkPending();
        var second = Assert.Throws<InvalidOperationException>(
            () => workspace.Provider.SynchronizeStream(workspace.Stream));

        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/GpuCorrectionStatus.cs:EndRead
        //         `Describe(hostGrew ? hostCode : deviceCode)` -> `Describe(hostCode)` (the host's code stays)
        // input: this test (the second report names the ladder)
        Assert.Contains("GpuBigIntDivRem.InverseSqrt (", second.Message);
        Assert.DoesNotContain(LadderName, second.Message);
    }
}
