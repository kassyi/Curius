#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A by-value parameter of a ref struct type is a variable of the function, so a change of its value is still there
/// after a barrier. The CPU paths leave the function at a barrier and enter it again with the argument of the caller, so
/// they keep the values of the parameter themselves; the expected values are those of the C# rules, worked out by hand.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class KeptParameterDifferentialTests
{
    private const int Threads = 32;

    private static int[] Expected(Func<int, int> ofThread) => Enumerable.Range(0, Threads).Select(ofThread).ToArray();

    // Runs a launch on every path and compares its whole output
    private static void Check(int[] expected, Action<int[]> launch)
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var o = new int[expected.Length];
            path.Run(() => launch(o));
            var wrong = Enumerable.Range(0, o.Length).Where(i => o[i] != expected[i]).ToArray();
            Assert.True(wrong.Length == 0,
                $"{path.Name}: " + string.Join(", ", wrong.Take(20).Select(i => $"[{i}] {o[i]}, not {expected[i]}")));
        }
    }

    private static int[] Ones(int formCount) => Enumerable.Repeat(1, Threads * formCount).ToArray();

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ElementChange_BeforeABarrier_IsReadAfterIt() =>
        Check(Ones(KeptParameterElementKernels.FormCount),
            static o => KeptParameterElementKernels.LaunchElementChangeKernel(o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AliasChange_BeforeABarrier_IsReadAfterIt() =>
        Check(Ones(KeptParameterAliasKernels.FormCount),
            static o => KeptParameterAliasKernels.LaunchAliasChangeKernel(o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void BufferChange_BeforeABarrier_IsReadAfterIt() =>
        Check(Ones(KeptParameterPointerKernels.FormCount),
            static o => KeptParameterPointerKernels.LaunchBufferChangeKernel(o, blockDimX: Threads));

    // Data is 2, every value is 2 * by, and Position starts at 1
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SpanBesideValues_ChangedBeforeTwoBarriers_KeepsTheValuesAndTheSpan() =>
        Check(Expected(static t => 20000 + (2 * (t + 1) + 1) * 1000 + 2 * (t + 1) * 111),
            static o => KeptParameterMixedKernels.LaunchSpanBesideValuesKernel(
                new int[Threads], o, blockDimX: Threads));

    // Data and Tag are 5, every value is by, and Position starts at 1
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NestedRefStruct_ChangedBeforeTwoBarriers_KeepsTheInnerValuesAndTheSpan() =>
        Check(Expected(static t => 50000 + (t + 1) * 1111 + 1000 + 5),
            static o => KeptParameterMixedKernels.LaunchNestedRefStructKernel(new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void BufferBesideSpan_ChangedBeforeTwoBarriers_KeepsEveryElement() =>
        Check(Expected(static t => 7000 + (t + 1 + 3) * 10 + t + 1),
            static o => KeptParameterMixedKernels.LaunchBufferBesideSpanKernel(
                new int[Threads], o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WholeValue_ReplacedBeforeABarrier_IsReadAfterIt() =>
        Check(Enumerable.Range(0, Threads).SelectMany(static t => new[] { t + 70, (t + 1) * 10 + 2, t }).ToArray(),
            static o => KeptParameterMixedKernels.LaunchWholeValueKernel(o, blockDimX: Threads));

    // PassOn: the callee changes its own copy (4 + t + 1), and the caller's stays 4
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SuspendingCallee_ChangesAParameter_KeepsItForTheFunctionThatOwnsIt() =>
        Check(Enumerable.Range(0, Threads).SelectMany(static t => new[] { 22, (t + 5) * 10 + 4, 135, 21, 1 }).ToArray(),
            static o => KeptParameterMixedKernels.LaunchSuspendingCalleeKernel(o, blockDimX: Threads));

    // The threads with an even index run ActiveMask together: bits 0 and 1 of 0x55555555 are 01
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskInABranch_ValueStored_IsReadAfterTheBranch() =>
        Check(Expected(static t => (t & 1) == 0 ? 1 : 9),
            static o => KeptParameterMixedKernels.LaunchActiveMaskKernel(o, blockDimX: Threads));

    // Data holds 1, 2 and Other 30, 40. Wait gives back 100, and each form adds the operand in front of it and what the
    // parameter holds after it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OperandChange_BeforeASuspendingCall_IsReadAfterIt() =>
        Check(Enumerable.Range(0, Threads)
                .SelectMany(static t => new[]
                {
                    t + 7 + 100 + t + 7,
                    2 + t + 100 + t,
                    2 + 100 + 30,
                    2 + 100 + 1,
                    t + 5 + 100 + t + 5,
                    0 + 100 + 6
                })
                .ToArray(),
            static o => KeptParameterOperandKernels.LaunchOperandChangeKernel(
                [1, 2], [30, 40], o, blockDimX: Threads));

    // A part that the function cannot name or that the frame cannot hold comes again from the argument, and the values
    // beside it are kept
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void PassedAgainPart_BesideChangedValues_KeepsTheValuesAndThePart() =>
        Check(Enumerable.Range(0, Threads)
                .SelectMany(static t => new[]
                {
                    3 * 100 + 9 * 10 + 56,
                    3 * 100 + 9 * 10 + 7,
                    3 * 100 + 9 * 10 + t * 10 + 3,
                    3 * 100 + 9 * 10 + 8 + t * 10,
                    4 * 100 + 40,
                    56 + 9 + 3,
                    8 * 100 + 8 + 16,
                    4 * 100 + 40,
                })
                .ToArray(),
            static o => PassedAgainParameterKernels.LaunchPassedAgainKernel(
                Enumerable.Range(0, Threads).Select(static t => t * 10).ToArray(), o, blockDimX: Threads));
}
