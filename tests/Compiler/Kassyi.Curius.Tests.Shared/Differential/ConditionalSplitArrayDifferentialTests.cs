#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An array-typed conditional expression that holds a split in a branch gives the array it picks the treatment of any
/// array: an element access checks for null, <c>.Length</c> is the length of the array, <c>foreach</c> visits its
/// elements and <c>?.</c> tests it for null. Each form runs with the first array, the second array and null on every
/// path; <c>.Length</c> also runs in the body of a loop and of a switch.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ConditionalSplitArrayDifferentialTests
{
    private const int ThreadCount = 32;

    private static readonly int[] s_first = [10, 20, 30, 40, 50];
    private static readonly int[] s_second = [100, 200, 300];

    // The condition is uniform: c is 1 for the first array, and 0 for the second, which the shuffle of the other branch
    // reads back as the index of the array to choose
    private static int Condition(bool first) => first ? 1 : 0;

    [SkippableTheory]
    [InlineData(true, 20)]
    [InlineData(false, 200)]
    [Scenario(TestScenario.HappyPath)]
    public void Index_PickedArray_IsReadAtTheElement(bool first, int expected)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[ThreadCount];
            path.Run(() => ConditionalSplitArrayDifferentialKernels.LaunchIndexKernel(
                [.. s_first], [.. s_second], Condition(first), result, gridDimX: 1, blockDimX: ThreadCount));
            AssertAll(path, expected, result);
        }
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Scenario(TestScenario.HappyPath)]
    public void IndexStore_PickedArray_IsWrittenAtTheElement(bool first)
    {
        int[] stored = [.. Enumerable.Range(1, ThreadCount)];
        int[] untouched = new int[ThreadCount];
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var a = new int[ThreadCount];
            var b = new int[ThreadCount];
            var result = new int[ThreadCount];
            path.Run(() => ConditionalSplitArrayDifferentialKernels.LaunchIndexStoreKernel(
                a, b, Condition(first), result, gridDimX: 1, blockDimX: ThreadCount));
            var picked = first ? a : b;
            var other = first ? b : a;
            Assert.True(stored.SequenceEqual(picked), $"{path.Name}: the picked array is [{string.Join(",", picked)}]");
            Assert.True(untouched.SequenceEqual(other), $"{path.Name}: the other array is [{string.Join(",", other)}]");
        }
    }

    [SkippableTheory]
    [InlineData(true, 5)]
    [InlineData(false, 3)]
    [Scenario(TestScenario.HappyPath)]
    public void Length_PickedArray_IsItsLength(bool first, int expected)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[ThreadCount];
            path.Run(() => ConditionalSplitArrayDifferentialKernels.LaunchLengthKernel(
                [.. s_first], [.. s_second], Condition(first), result, gridDimX: 1, blockDimX: ThreadCount));
            AssertAll(path, expected, result);
        }
    }

    [SkippableTheory]
    [InlineData(true, 5)]
    [InlineData(false, 3)]
    [Scenario(TestScenario.HappyPath)]
    public void LengthCall_PickedArrayAfterSuspendingCall_IsItsLength(bool first, int expected)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[ThreadCount];
            path.Run(() => ConditionalSplitArrayDifferentialKernels.LaunchLengthCallKernel(
                [.. s_first], [.. s_second], Condition(first), result, gridDimX: 1, blockDimX: ThreadCount));
            AssertAll(path, expected, result);
        }
    }

    [SkippableTheory]
    [InlineData("ForLoop", true, 10)]
    [InlineData("ForLoop", false, 6)]
    [InlineData("While", true, 10)]
    [InlineData("While", false, 6)]
    [InlineData("Switch", true, 5)]
    [InlineData("Switch", false, 3)]
    [Scenario(TestScenario.Boundary)]
    public void Length_InLoopOrSwitchBody_IsItsLength(string form, bool first, int expected)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[ThreadCount];
            path.Run(() =>
            {
                int c = Condition(first);
                switch (form)
                {
                    case "ForLoop":
                        ConditionalSplitArrayDifferentialKernels.LaunchForLoopLengthKernel(
                            [.. s_first], [.. s_second], c, result, gridDimX: 1, blockDimX: ThreadCount);
                        break;
                    case "While":
                        ConditionalSplitArrayDifferentialKernels.LaunchWhileLengthKernel(
                            [.. s_first], [.. s_second], c, result, gridDimX: 1, blockDimX: ThreadCount);
                        break;
                    default:
                        ConditionalSplitArrayDifferentialKernels.LaunchSwitchLengthKernel(
                            [.. s_first], [.. s_second], c, result, gridDimX: 1, blockDimX: ThreadCount);
                        break;
                }
            });
            AssertAll(path, expected, result);
        }
    }

    [SkippableTheory]
    [InlineData(true, 150)]
    [InlineData(false, 600)]
    [Scenario(TestScenario.HappyPath)]
    public void ForEach_PickedArray_VisitsEveryElement(bool first, int expected)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[ThreadCount];
            path.Run(() => ConditionalSplitArrayDifferentialKernels.LaunchForEachKernel(
                [.. s_first], [.. s_second], Condition(first), result, gridDimX: 1, blockDimX: ThreadCount));
            AssertAll(path, expected, result);
        }
    }

    [SkippableTheory]
    [InlineData(true, false, 5)]
    [InlineData(false, false, 3)]
    [InlineData(true, true, -1)]
    [Scenario(TestScenario.Boundary)]
    public void NullConditionalLength_PickedArray_IsItsLengthOrMinusOneForNull(bool first, bool nullFirst, int expected)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[ThreadCount];
            path.Run(() => ConditionalSplitArrayDifferentialKernels.LaunchNullCondLenKernel(
                nullFirst ? null : [.. s_first], [.. s_second], Condition(first), result,
                gridDimX: 1, blockDimX: ThreadCount));
            AssertAll(path, expected, result);
        }
    }

    // C#: the array that is null throws NullReferenceException at the access
    [SkippableTheory]
    [InlineData("Index")]
    [InlineData("IndexStore")]
    [InlineData("Length")]
    [InlineData("LengthCall")]
    [InlineData("ForEach")]
    [Scenario(TestScenario.SadPath)]
    public void NullArray_PickedArray_ThrowsNullReference(string form)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var b = new int[ThreadCount];
            var result = new int[ThreadCount];
            Assert.Throws<NullReferenceException>(() => path.Run(() => Launch(form, b, result)));
        }
    }

    internal static void Launch(string form, int[] b, int[] result)
    {
        const int Grid = 1;
        switch (form)
        {
            case "Index":
                ConditionalSplitArrayDifferentialKernels.LaunchIndexKernel(
                    null, b, 1, result, gridDimX: Grid, blockDimX: ThreadCount);
                break;
            case "IndexStore":
                ConditionalSplitArrayDifferentialKernels.LaunchIndexStoreKernel(
                    null, b, 1, result, gridDimX: Grid, blockDimX: ThreadCount);
                break;
            case "Length":
                ConditionalSplitArrayDifferentialKernels.LaunchLengthKernel(
                    null, b, 1, result, gridDimX: Grid, blockDimX: ThreadCount);
                break;
            case "LengthCall":
                ConditionalSplitArrayDifferentialKernels.LaunchLengthCallKernel(
                    null, b, 1, result, gridDimX: Grid, blockDimX: ThreadCount);
                break;
            case "ForEach":
                ConditionalSplitArrayDifferentialKernels.LaunchForEachKernel(
                    null, b, 1, result, gridDimX: Grid, blockDimX: ThreadCount);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(form), form, null);
        }
    }

    private static void AssertAll(DiffPathRunner path, int expected, int[] result) =>
        Assert.True(
            result.All(v => v == expected),
            $"{path.Name}: expected {expected} on every thread, got [{string.Join(",", result)}]");
}
