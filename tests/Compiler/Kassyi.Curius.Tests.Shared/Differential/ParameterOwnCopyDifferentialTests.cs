#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A by-value parameter is a variable of its own from the moment the function starts (#3065): a change of it lasts
/// across a barrier, and a change of the caller's variable does not reach it. The expected values are those of the C#
/// rules, worked out by hand.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ParameterOwnCopyDifferentialTests
{
    private const int Threads = 32;

    private static int[] Data() => Enumerable.Range(0, Threads).Select(static i => i * 10).ToArray();

    private static int[] Other() => Enumerable.Range(1000, Threads).ToArray();

    // Runs a kernel on every path and names each form whose block has a wrong value
    private static void Check((string Name, Func<int, int> Value)[] forms, Action<int[]> launch)
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var o = new int[forms.Length * Threads];
            path.Run(() => launch(o));
            var wrong = new List<string>();
            for (var i = 0; i < o.Length; i++)
            {
                var (name, value) = forms[i / Threads];
                var t = i % Threads;
                if (o[i] != value(t))
                {
                    wrong.Add($"{name}[{t}] {o[i]}, not {value(t)}");
                }
            }

            Assert.True(wrong.Count == 0, $"{path.Name}: {string.Join("; ", wrong.Take(20))}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceToTheArgument_WrittenBeforeABarrier_DoesNotChangeTheParameter() =>
        Check(
            [
                ("Field", static _ => 49),
                ("FieldOfAnUnchangedParameter", static _ => 9),
                ("Element", static _ => 49),
                ("TwoBarriers", static _ => 48),
                ("Nested", static _ => 49),
                ("WholeVariable", static _ => 49),
                ("BesideSpan", static t => 49 + t * 10),
                ("Primary", static t => t * 10 + t + 3),
                ("ReadInt", static _ => 49),
                ("ReadCounter", static _ => 49)
            ],
            static o => OwnCopyAliasKernels.LaunchAliasKernel(Data(), o, blockDimX: Threads));

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
    // The arguments are evaluated from left to right, so the parameter gets the value before the change
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ArgumentChangedByALaterOne_PassedToASuspendingCallee_KeepsTheEarlierValue()
    {
        Check([("ChangedByALaterArgument", static _ => 45)],
            static o => OwnCopyArgumentOrderKernels.LaunchChangedByALaterArgumentKernel(o, blockDimX: Threads));
        Check([("IncrementedByALaterArgument", static _ => 44)],
            static o => OwnCopyArgumentOrderKernels.LaunchIncrementedByALaterArgumentKernel(o, blockDimX: Threads));
        Check([("SpanChangedByALaterArgument", static t => 45 + t * 10)],
            static o => OwnCopyArgumentOrderKernels.LaunchSpanChangedByALaterArgumentKernel(Data(), o, blockDimX: Threads));
        Check([("NewArgument", static t => t * 10 + 1)],
            static o => OwnCopyArgumentOrderKernels.LaunchNewArgumentKernel(o, blockDimX: Threads));
        Check([("SlicedArgument", static t => (t & 15) * 10 + 10)],
            static o => OwnCopyArgumentOrderKernels.LaunchSlicedArgumentKernel(Data(), o, blockDimX: Threads));
        Check([("SumOfASlice", static t => (t & 15) * 20 + 10)],
            static o => OwnCopyArgumentOrderKernels.LaunchSumOfASliceKernel(Data(), o, blockDimX: Threads));
    }
#endif

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void MovedPointer_WrittenThroughBeforeABarrier_ChangesTheParameter() =>
        Check(
            [
                ("PostIncrement", static t => (t + 1) * 10 + 2),
                ("PreIncrement", static t => t + 1),
                ("CompoundAssignment", static t => t + 1),
                ("AssignmentExpression", static t => t + 1),
                ("IncrementedArgument", static t => t + 1),
                ("SwitchExpression", static t => (t & 1) == 0 ? (t + 1) * 100 : t + 1),
                ("Decrement", static t => (t + 2) * 10 + 3),
                ("Loop", static t => 2 * t),
                ("ChainedAssignment", static t => t + 1),
                ("StoredIncrement", static t => t + 1),
                ("IndexedIncrement", static t => t + 1),
                ("PassedToACallee", static _ => 49),
                ("SpanElement", static t => t + 1),
                ("SpanFill", static t => 2 * (t + 1)),
                ("SpanArgument", static t => t + 1)
            ],
            static o => OwnCopyPointerKernels.LaunchPointerKernel(o, blockDimX: Threads));

    // The last three change a copy: only the elements of an array or a span are shared with the caller
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void EachKindOfType_ChangedBeforeABarrier_KeepsItsValues() =>
        Check(
            [
                ("ArrayBesideValue", static t => t * 10 + t + 1),
                ("ArrayInAPlainStruct", static t => t * 10 + t + 1),
                ("PlainStruct", static t => t * 10 + t + 1),
                ("Generic", static t => t + 1),
                ("PrivateRefStruct", static t => t * 10 + t + 1),
                ("PrimaryConstructor", static t => t * 10 + t + 3),
                ("Inside", static t => t * 10 + t + 1),
                ("ValuesOfTheCaller", static _ => 1545),
                ("ArrayElementOfTheCaller", static t => (7 + t) * 1000 + 400 + t),
                ("SpanElementOfTheCaller", static t => (7 + t) * 1000 + 400 + t)
            ],
            static o => OwnCopyTypeKernels.LaunchTypeKernel(Data(), Data(), Data(), o, blockDimX: Threads));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void EachWayToChange_BeforeABarrier_IsReadAfterIt() =>
        Check(
            [
                ("Extension", static t => t + 1),
                ("RefConditional", static t => (t & 1) == 0 ? (t + 1) * 100 : t + 1),
                ("RefConditionalArgument", static t => (t & 1) == 0 ? (t + 1) * 100 : t + 1),
                ("MemberOfARefConditional", static t => (t & 1) == 0 ? (t + 1) * 100 : t + 1),
                ("LocalFunction", static t => t + 1),
                ("PartialFunction", static t => t + 1),
                ("ExpressionBody", static t => t + 2),
                ("SuspendingRefCallee", static t => (t + 3) * 10 + 1),
                ("ChangeInALoop", static t => t & 15),
                ("EarlyReturn", static t => t < 5 ? t : t + 1)
            ],
            static o => OwnCopyChangeKernels.LaunchChangeKernel(o, blockDimX: Threads));

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void FormThatAStateMachineCannotKeep_RunsOnTheStackModel_KeepsTheChange()
    {
        Check([("HeldPointer", static t => t + 2)],
            static o => OwnCopyStackKernels.LaunchHeldPointerKernel(o, blockDimX: Threads));
        Check([("ReplacedArray", static t => t + 1000 + t)],
            static o => OwnCopyStackKernels.LaunchReplacedArrayKernel(Data(), Other(), o, blockDimX: Threads));
        Check([("ReplacedSpanOfAnAlias", static t => 49 + t * 10)],
            static o => OwnCopyStackKernels.LaunchReplacedSpanOfAnAliasKernel(Data(), o, blockDimX: Threads));
        Check([("RefAssignment", static t => (t + 1) * 10)],
            static o => OwnCopyStackKernels.LaunchRefAssignmentKernel(o, blockDimX: Threads));
        Check([("FieldOfAnUnkeptArgument", static t => 49 + t * 10)],
            static o => OwnCopyStackKernels.LaunchFieldOfAnUnkeptArgumentKernel(Data(), o, blockDimX: Threads));
        Check([("UnkeptArgumentBehindAReference", static t => 49 + t * 10)],
            static o => OwnCopyStackKernels.LaunchUnkeptArgumentBehindAReferenceKernel(Data(), o, blockDimX: Threads));
        Check([("UnkeptArgumentWrittenWhole", static t => 4 + t * 10)],
            static o => OwnCopyStackKernels.LaunchUnkeptArgumentWrittenWholeKernel(Data(), o, blockDimX: Threads));
        Check([("ReplacedCapturedArray", static t => t + 1000 + t)],
            static o => OwnCopyStackKernels.LaunchReplacedCapturedArrayKernel(Data(), Other(), o, blockDimX: Threads));
        Check([("CapturedValueOfAnElement", static t => t + 1)],
            static o => OwnCopyStackKernels.LaunchCapturedValueOfAnElementKernel(Data(), o, blockDimX: Threads));
    }
#endif
}
