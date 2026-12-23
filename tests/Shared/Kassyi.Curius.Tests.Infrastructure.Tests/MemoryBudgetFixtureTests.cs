#nullable enable
using System.Globalization;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Tests.Infrastructure.Tests;

/// <summary>
/// The fixture of <see cref="MemoryBudgetBreachTests"/>: allocates and touches native memory, 16 MB in a normal run and
/// the size of <see cref="AllocationVariable"/> when that test runs this assembly as a child process.
/// </summary>
public class MemoryBudgetFixtureTests
{
    /// <summary>
    /// The environment variable with the size to allocate, in MB.
    /// </summary>
    public const string AllocationVariable = "CURIUS_MEMORY_FIXTURE_MB";

    /// <summary>
    /// The environment variable that makes <see cref="Snapshot_WhileThePoolIsBlocked_IsTaken"/> do its work: the file
    /// that gets the text of the breach once the test has checked it.
    /// </summary>
    public const string BlockPoolVariable = "CURIUS_MEMORY_FIXTURE_BLOCK_POOL";

    private const int DefaultMegabytes = 16;
    private const int PageSize = 4096;

    // More than the threads that the pool adds (one or two per second) while the snapshot is waited for
    private const int BlockedWorkItems = 4096;

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Allocate_PastBudget_TouchesAllBytes()
    {
        string? text = Environment.GetEnvironmentVariable(AllocationVariable);
        bool parsed = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value);
        int megabytes = parsed ? value : DefaultMegabytes;
        long bytes = (long)megabytes * 1024 * 1024;

        long touched = 0;
        IntPtr block = Marshal.AllocHGlobal((nint)bytes);
        try
        {
            // Native and touched, so the allocation counts on Windows (commit) and on Linux (resident pages) alike
            for (long offset = 0; offset < bytes; offset += PageSize)
            {
                Marshal.WriteByte((nint)block + (nint)offset, 1);
                touched += PageSize;
            }

            // On Linux the watchdog reads the current private memory, not a kernel high-water mark: sample while the
            // block is held, so the breach does not depend on the background sampler running during the touch
            MemoryBudget.Current?.Sample();
        }
        finally
        {
            Marshal.FreeHGlobal(block);
        }

        Assert.Equal(bytes, touched);
    }

    /// <summary>
    /// Takes a real snapshot while blocked work holds the thread pool. Only the child process that sets
    /// <see cref="BlockPoolVariable"/> does it: it would stall the tests that run beside it.
    /// </summary>
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Snapshot_WhileThePoolIsBlocked_IsTaken()
    {
        if (Environment.GetEnvironmentVariable(BlockPoolVariable) is not { Length: > 0 } resultFile)
        {
            return;
        }

        long peak = 0;
        var watchdog = new MemoryWatchdog(
            "Fixture",
            1,
            ProcessMemory.MetricName,
            () => peak,
            static () => 0,
            static () => MemoryDump.Collect("Fixture", "blocked-pool"),
            MemoryDump.Timeout + TimeSpan.FromSeconds(10)
        );
        watchdog.TestStarting("A.Breaches");
        peak = 2;

        string? failure;
        using var release = new ManualResetEvent(false);
        using var blocked = new CountdownEvent(BlockedWorkItems);
        for (int i = 0; i < BlockedWorkItems; i++)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                release.WaitOne();
                blocked.Signal();
            });
        }

        try
        {
            // The breach is seen on a thread outside the pool, as the sampler of MemoryBudget sees it. Work that a pool
            // thread queues itself gets ahead of the blocked items once that thread waits, which would hide the problem
            var sampler = new Thread(watchdog.Sample);
            sampler.Start();
            sampler.Join();
            failure = watchdog.TestFinished("A.Breaches");
        }
        finally
        {
            release.Set();
            blocked.Wait();
        }

        // The snapshot names its files, or says why the tool failed (no network for dotnet dnx, for example)
        Assert.Contains("Heap snapshot", failure, StringComparison.Ordinal);
        Assert.DoesNotContain("did not", failure, StringComparison.Ordinal);
        File.WriteAllText(resultFile, failure);
    }
}
