#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Suspending calls between a function with an unsafe managed frame (a struct taken by pointer) and one with a safe
/// frame (a class), in both directions (#1253). The expected values are worked out by hand from the kernels.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class FrameKindDifferentialTests
{
    private const int Threads = 32;

    // Runs a launch on every path and compares its output with the value of each thread
    private static void Check(Func<int, int> ofThread, Action<int[]> launch)
    {
        var expected = Enumerable.Range(0, Threads).Select(ofThread).ToArray();
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var o = new int[Threads];
            path.Run(() => launch(o));
            Assert.True(expected.SequenceEqual(o), $"{path.Name}: {string.Join(", ", o)}");
        }
    }

    // What the next thread wrote
    private static int Next(int t) => (t + 1) % Threads + 1;

    // The even or the odd half of the warp
    private static int Half(int t) => unchecked((int)((t & 1) == 0 ? 0x55555555u : 0xAAAAAAAAu));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void UnsafeCallee_CalledFromSafeKernel_KeepsItsLocals() =>
        Check(static t => t * 100 + Next(t),
            static o => SafeFrameKernels.LaunchSafeCallsUnsafeKernel(new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SafeCallee_CalledFromUnsafeKernel_KeepsItsLocals() =>
        Check(static t => t * 100 + Next(t),
            static o => UnsafeFrameKernels.LaunchUnsafeCallsSafeKernel(new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PointerToAKeptLocal_CalledFromSafeKernel_WritesTheFrame() =>
        Check(static t => t * 100 + 7 + Next(t),
            static o => SafeFrameKernels.LaunchSafeCallsPointerWriterKernel(new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PrivateCalleeWithUnsafeBlock_CalledFromSafeKernel_KeepsItsLocals() =>
        Check(static t => (t + 6) * 100 + (t + 1) % Threads + 6,
            static o => SafeFrameKernels.LaunchSafeCallsPrivateBlockKernel(new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void UnsafeCallee_CalledInALoop_StartsEachCallAnew() =>
        Check(static t => 3 * (t * 100 + 7 + Next(t)) + 3,
            static o => SafeFrameKernels.LaunchSafeCallsUnsafeInLoopKernel(new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SafeCallee_CalledInALoop_StartsEachCallAnew() =>
        Check(static t => 3 * (t * 100 + Next(t)) + 3,
            static o => UnsafeFrameKernels.LaunchUnsafeCallsSafeInLoopKernel(new int[Threads], o, blockDimX: Threads));

    // safe kernel -> unsafe -> safe -> unsafe
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NestedCallees_FromSafeKernel_AlternateBetweenTheFrames() =>
        Check(static t => t * 100 + Next(t) + 2,
            static o => SafeFrameKernels.LaunchSafeNestedKernel(new int[Threads], o, blockDimX: Threads));

    // unsafe kernel -> safe -> unsafe
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NestedCallees_FromUnsafeKernel_AlternateBetweenTheFrames() =>
        Check(static t => t * 100 + Next(t) + 1,
            static o => UnsafeFrameKernels.LaunchUnsafeNestedKernel(new int[Threads], o, blockDimX: Threads));

    // The halves of the warp call the same function from two places at the same time; only the numbers of the two frames
    // keep their collectives apart
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CollectiveCalledFromTwoBranches_FromSafeKernel_IsNumberedApart() =>
        Check(Half, static o => SafeFrameKernels.LaunchSafeCallsUnsafeInBothBranchesKernel(o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CollectiveCalledFromTwoBranches_FromUnsafeKernel_IsNumberedApart() =>
        Check(Half, static o => UnsafeFrameKernels.LaunchUnsafeCallsSafeInBothBranchesKernel(o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LibraryUnsafeCallee_CalledFromSafeKernel_RunsThroughTheEntries() =>
        Check(static t => t * 10 + 7 + Next(t),
            static o => SafeFrameKernels.LaunchSafeCallsLibraryUnsafeKernel(new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LibraryCallees_CalledFromUnsafeKernel_KeepTheirLocals() =>
        Check(static t => (t * 10 + 7 + Next(t)) * 1000 + t * 10 + Next(t),
            static o => UnsafeFrameKernels.LaunchUnsafeCallsLibraryKernel(
                new int[Threads], new int[Threads], o, blockDimX: Threads));
}
