#nullable enable
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// What <c>CaptureGate</c> keeps right around a recorded or refused operation: buffers, caches, modules, threads and
/// streams. The outcome of each public member is in <see cref="CaptureGateTableTests"/>.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class CaptureGateTests
{
    private const int Words = 8;
    private static readonly BigInteger s_a = (BigInteger.One << 200) + 12345;
    private static readonly BigInteger s_b = (BigInteger.One << 90) + 7;

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Count_ReplayedAfterTheHostMemoryIsReused_KeepsTheLength()
    {
        // mutant: VectorCountExpression.cs the length copied from a host array instead of written as a value (refused
        //         by the gate; without the gate the graph reads the array that is long gone)
        using var workspace = NewWorkspace();
        using var values = new GpuBigIntArray(workspace, 5, 2);
        using var kept = new GpuBigUInt(workspace, 1);
        using var graph = UserCapture.Record(workspace, () =>
        {
            using var count = values.AsVectorizedEnumerable().Count().Evaluate(workspace);
            kept.CopyFrom(count.Value, numWords: 1);
        });

        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var filler = new uint[1000][];
            for (var j = 0; j < filler.Length; j++)
            {
                filler[j] = [uint.MaxValue, uint.MaxValue];
            }

            workspace.Provider.CopyHostToDevice(kept.DevicePointer, [99], 1, workspace.Stream);
            graph.Launch();
            Assert.Equal(5, kept.ToBigInteger());
            GC.KeepAlive(filler);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void FirstOperationOfANewContext_DuringCapture_LoadsItsModuleAndIsRecorded()
    {
        // The module of the kernel loads into the new context while the stream of the user captures: the globals of the
        // module are written on another stream.
        // mutant: src/Runtime/Kassyi.Curius.Runtime/Aot/DeviceErrorSlot.cs:WriteGlobal `cuMemcpyHtoDAsync_v2(..., stream)` -> `cuMemcpyHtoD_v2(...)`
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(FirstOperationOfANewContext_DuringCapture_LoadsItsModuleAndIsRecorded);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            // The modes that forbid some calls can end the process (see CaptureUnsafeCallTests)
            IsolatedTestProcess.Run(typeof(CaptureGateTests), Name);
            return;
        }

        AssertFirstOperationIsRecorded(CUstreamCaptureMode.Relaxed);
        AssertFirstOperationIsRecorded(CUstreamCaptureMode.ThreadLocal);
        AssertFirstOperationIsRecorded(CUstreamCaptureMode.Global);
    }

    private static void AssertFirstOperationIsRecorded(CUstreamCaptureMode mode)
    {
        using var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
        using var context = workspace.ActivateContext();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        using var b = GpuBigUInt.FromBigInteger(workspace, s_b, Words);
        using var product = new GpuBigUInt(workspace, 2 * Words);
        using var graph = UserCapture.Record(workspace, mode, () => GpuBigIntMath.Mul(a, b, product));

        Assert.Equal(BigInteger.Zero, product.ToBigInteger());
        graph.Launch();
        Assert.Equal(s_a * s_b, product.ToBigInteger());
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RefusedOperation_AfterEnqueueingWork_LeavesNoBufferBehind()
    {
        // mutant: UserCaptureRecord.cs:EndSession `ReturnCleared` call removed (the buffers stay parked)
        // mutant: DefaultGpuMemoryManager.cs:ClearDiscarded the loop `foreach (var buffer in freed)` removed (the pool hands out what was
        //         there before)
        const int Width = 1000; // no temporary of the product has it, so the pool gives back this very buffer
        using var workspace = NewWorkspace();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        var before = workspace.GetMemoryStatistics();
        using var graph = UserCapture.Record(workspace, () => Assert.Throws<NotSupportedException>(() =>
            CaptureGate.Run(workspace, workspace, a, static (workspace, a) =>
            {
                using (var temp = new GpuBigUInt(workspace, Width))
                {
                    FillWithOnes(temp);
                    GpuBigIntMath.Mul(a, a, temp);
                }

                a.IsZero();
            })));

        var after = workspace.GetMemoryStatistics();
        Assert.Equal(before.DeferredBuffers, after.DeferredBuffers);
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
        using var reused = new GpuBigUInt(workspace, Width);
        Assert.Equal(after.DriverAllocations, workspace.GetMemoryStatistics().DriverAllocations);
        Assert.Equal(BigInteger.Zero, reused.ToBigInteger());
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DroppedRecord_BufferStillHeld_IsClear()
    {
        // The driver gives memory with old words, and the clear of the allocation is dropped with the record.
        // mutant: DefaultGpuMemoryManager.cs:ClearDiscarded the loop `foreach (var buffer in leased)` removed
        using var workspace = NewWorkspace();
        GpuBigUInt? held = null;
        using var graph = UserCapture.Record(workspace, () => Assert.Throws<InvalidOperationException>(() =>
            CaptureGate.Run(workspace, workspace, action =>
            {
                held = new GpuBigUInt(action, 1 << 12);
                FillWithOnes(held.Value);
                throw new InvalidOperationException("dropped");
            })));

        Assert.True(held.HasValue);
        using var buffer = held.Value;
        Assert.Equal(BigInteger.Zero, buffer.ToBigInteger());
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void BufferOfAnEarlierOperation_FreedInADroppedRecord_IsNotReused()
    {
        // The graph writes the buffer (it holds the first sum), so nobody else may get it, whatever the record does.
        // mutant: DefaultGpuMemoryManager.cs:Defer `(!session.ForUser || session.Owns(buffer))` -> `true`
        using var workspace = NewWorkspace();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        using var b = GpuBigUInt.FromBigInteger(workspace, s_b, Words);
        var sum = new GpuBigUInt(workspace, 1000);
        var pointer = sum.DevicePointer;
        using var graph = UserCapture.Record(workspace, () =>
        {
            GpuBigIntMath.Add(a, b, sum);
            Assert.Throws<InvalidOperationException>(() => CaptureGate.Run(workspace, sum, static sum =>
            {
                sum.Dispose();
                throw new InvalidOperationException("dropped");
            }));
        });

        using var other = new GpuBigUInt(workspace, 1000);
        Assert.NotEqual(pointer, other.DevicePointer);
        graph.Launch();
        Assert.Equal(BigInteger.Zero, other.ToBigInteger());
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TemporariesOfARecordedOperation_AreNotReusedAfterTheCapture()
    {
        // mutant: UserCaptureRecord.cs:EndSession `if (_added)` branch removed
        using var workspace = NewWorkspace();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        using var b = GpuBigUInt.FromBigInteger(workspace, s_b, Words);
        using var result = new GpuBigUInt(workspace, 40);
        using var graph = UserCapture.Record(workspace,
            () => ((a + b) * (a + b)).Node.Evaluate(workspace, result));

        // Buffers of every size the evaluation can have used, filled with ones
        var held = new List<GpuBigUInt>();
        for (var words = 1; words <= 40; words++)
        {
            var buffer = new GpuBigUInt(workspace, words);
            workspace.Provider.CopyHostToDevice(buffer.DevicePointer, Enumerable.Repeat(1u, words).ToArray(), words,
                workspace.Stream);
            held.Add(buffer);
        }

        graph.Launch();
        Assert.Equal((s_a + s_b) * (s_a + s_b), result.ToBigInteger());
        foreach (var buffer in held)
        {
            Assert.All(buffer.ToHostArray(), static word => Assert.Equal(1u, word));
            buffer.Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void BufferOfThePool_AllocatedDuringCapture_IsClearAtEveryLaunch()
    {
        // PadTo relies on a clear buffer for its high words, and the product then writes them. The second launch must
        // not find them.
        // mutant: DefaultGpuMemoryManager.cs:AllocateBuffer `session is { ForUser: true }` -> `false`
        using var workspace = NewWorkspace();
        var value = (BigInteger.One << (32 * Words)) - 1;
        using var a = GpuBigUInt.FromBigInteger(workspace, value, Words);
        using var kept = new GpuBigUInt(workspace, Words + 1);
        new GpuBigUInt(workspace, Words + 1).Dispose(); // the pool has a buffer of the width
        var driver = workspace.GetMemoryStatistics().DriverAllocations;
        GpuBigUInt? padded = null;
        using var graph = UserCapture.Record(workspace, () =>
        {
            padded = a.PadTo(Words + 1);
            GpuBigIntMath.Mul(padded.Value, 5u, padded.Value);
            kept.CopyFrom(padded.Value);
        });

        Assert.Equal(driver, workspace.GetMemoryStatistics().DriverAllocations);
        for (var i = 0; i < 3; i++)
        {
            graph.Launch();
            Assert.Equal(value * 5, kept.ToBigInteger());
        }

        padded?.Dispose();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Operation_AfterTheUserCaptureIsInvalidated_FailsAndWorksAgainAfterwards()
    {
        // An invalidated capture is not "no capture": the operation may not run on the stream, and a buffer freed
        // meanwhile is parked instead of being cleared on it.
        // mutant: CaptureGate.cs:IsConfirmedIdle `status == CUstreamCaptureStatus.None` ->
        //         `status != CUstreamCaptureStatus.Active`
        using var workspace = NewWorkspace();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        using var b = GpuBigUInt.FromBigInteger(workspace, s_b, Words);
        using var result = new GpuBigUInt(workspace, Words + 1);
        var freed = new GpuBigUInt(workspace, Words);
        var parked = workspace.GetMemoryStatistics().DeferredBuffers;
        var stream = workspace.Stream;
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.Relaxed));
        Assert.NotEqual(CUresult.CudaSuccess, CudaDriverApi.cuStreamSynchronize(stream));

        var failure = Assert.Throws<CudaException>(() => GpuBigIntMath.Add(a, b, result));
        Assert.Equal(CUresult.CudaErrorStreamCaptureInvalidated, failure.Result);
        freed.Dispose();
        Assert.Equal(parked + 1, workspace.GetMemoryStatistics().DeferredBuffers);

        _ = CudaDriverApi.cuStreamEndCapture(stream, out _);
        GpuBigIntMath.Add(a, b, result);
        Assert.Equal(s_a + s_b, result.ToBigInteger());
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Operations_OfSeveralThreads_AreRecordedOneByOne()
    {
        // mutant: UserCaptureRecord.cs:Begin `Monitor.Enter` and the matching exits removed (a second record fails, or
        //         two nodes take the same dependency and one drops out of the order of the stream)
        const int Threads = 4;
        const int PerThread = 8;
        using var workspace = NewWorkspace();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        var sums = new GpuBigUInt[Threads * PerThread];
        for (var i = 0; i < sums.Length; i++)
        {
            sums[i] = new GpuBigUInt(workspace, Words + 1);
        }

        var nodes = 0;
        using var graph = UserCapture.Record(workspace, () =>
        {
            Parallel.For(0, Threads, new ParallelOptions { MaxDegreeOfParallelism = Threads }, thread =>
            {
                for (var i = 0; i < PerThread; i++)
                {
                    var index = thread * PerThread + i;
                    GpuBigIntMath.Add(a, (uint)index, sums[index]);
                }
            });
            nodes = UserCapture.State(workspace.Stream).Nodes;
        });

        Assert.Equal(sums.Length, nodes);
        graph.Launch();
        for (var i = 0; i < sums.Length; i++)
        {
            Assert.Equal(s_a + i, sums[i].ToBigInteger());
            sums[i].Dispose();
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CachesFilledOnDemand_AfterARefusedFirstUse_HoldTheRightValues()
    {
        // The twiddles of the transform, the powers and the constants of the functions are computed at their first use,
        // which the capture refuses or drops here; a cache that remembered it as done would give wrong values below.
        // mutant: CaptureGate.cs:ThrowIfCannotUpload body removed
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot, useIsolatedContext: true);
        using var context = workspace.ActivateContext();
        var wide = (BigInteger.One << 40_000) - 12345;
        using var a = GpuBigUInt.FromBigInteger(workspace, wide, 1280);
        using var product = new GpuBigUInt(workspace, 2560);
        using var x = new GpuBigFloat(GpuBigUInt.FromBigInteger(workspace, 3, 4), 0, false);
        using (UserCapture.Record(workspace, () =>
        {
            _ = Record.Exception(() => GpuBigIntMath.MultiplyNtt(a, a, product));
            Assert.Throws<NotSupportedException>(() => GpuBigIntMath.Pow10(workspace, 50));
            Assert.Throws<NotSupportedException>(() => x.Divide(x));
        }))
        {
        }

        GpuBigIntMath.MultiplyNtt(a, a, product);
        Assert.Equal(wide * wide, product.ToBigInteger());
        using var power = GpuBigIntMath.Pow10(workspace, 50);
        Assert.Equal(BigInteger.Pow(10, 50), power.ToBigInteger());

        // Warm now: the transform is recorded and replayed
        product.Clear();
        using var graph = UserCapture.Record(workspace, () => GpuBigIntMath.MultiplyNtt(a, a, product));
        graph.Launch();
        Assert.Equal(wide * wide, product.ToBigInteger());
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ExecutionContextOnAnotherStream_WhileTheWorkspaceStreamIsIdle_ComputesTheValue()
    {
        using var workspace = NewWorkspace();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        using var b = GpuBigUInt.FromBigInteger(workspace, s_b, Words);
        using var active = workspace.ActivateContext();
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, 1));
        try
        {
            workspace.Provider.SynchronizeStream(workspace.Stream);
            var context = new GpuBigIntExecutionContext(workspace, workspace.MemoryManager, stream);
            using var result = new BigIntExpressionVisitor(context).Visit((a * b).Node);
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream));
            var words = new uint[result.Handle.NumWords];
            workspace.Provider.CopyDeviceToHost(words, result.Handle.DevicePointer, words.Length, workspace.Stream);
            Assert.Equal(s_a * s_b, new BigInteger(MemoryMarshal.AsBytes<uint>(words), isUnsigned: true));
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(stream));
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RefusedOperation_NamesTheOperation()
    {
        // The caller knows the operation it called, not the one inside it that reads.
        // mutant: CaptureGate.cs:Open `t_operation ??= name; return new Scope(direct, operation, record);` without the assignment
        using var workspace = NewWorkspace();
        using var a = GpuBigUInt.FromBigInteger(workspace, s_a, Words);
        using var graph = UserCapture.Record(workspace, () =>
        {
            var refused = Assert.Throws<NotSupportedException>(() => GpuBigIntMath.Gcd(a, a, a));
            Assert.Contains(nameof(GpuBigIntMath.Gcd), refused.Message);
            refused = Assert.Throws<NotSupportedException>(() =>
                CaptureGate.Run(workspace, a, static a => a.IsZero(), "Outer"));
            Assert.StartsWith("Outer waits", refused.Message);
        });
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WorkOutsideARecord_DuringCapture_IsRefused()
    {
        // What a public member that forgets CaptureGate.Run gets
        // mutant: CaptureGate.cs:TakeForManager the `else` branch returns the stream
        using var workspace = NewWorkspace();
        using var result = new GpuBigUInt(workspace, 1);
        using var graph = UserCapture.Record(workspace, () =>
        {
            Assert.Throws<NotSupportedException>(() =>
                workspace.Provider.ClearMemoryAsync(result.DevicePointer, 1, workspace.OperationStream));
            Assert.Equal((CUstreamCaptureStatus.Active, 0), UserCapture.State(workspace.Stream));
        });
    }

    // Puts words into a buffer at once, as if the driver had given memory that was used before. On a stream of its own,
    // because the one of the workspace captures.
    private static void FillWithOnes(GpuBigUInt buffer)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, 1));
        try
        {
            CudaException.ThrowIfError(
                CudaDriverApi.cuMemsetD32Async(buffer.DevicePointer, 1, buffer.NumWords, stream));
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream));
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(stream));
        }
    }

    private static GpuWorkspace NewWorkspace()
    {
        CudaCapability.EnsureGpuAvailable();
        return new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
    }
}
