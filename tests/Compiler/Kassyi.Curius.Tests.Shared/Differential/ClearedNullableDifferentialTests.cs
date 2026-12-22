#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Core;
using K = Kassyi.Curius.Tests.Shared.Differential.ClearedNullableDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Launches whose kernel writes an element through a nullable field of a <c>ref T?</c> argument and then sets the argument
/// to <see langword="null"/>. The array is still the caller's, so in C# the write stays.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class ClearedNullableDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    private static void AssertCleared(DiffPathRunner path, bool hasValue, int[] expected, int[] actual)
    {
        Assert.False(hasValue, $"{path.Name}: the argument still has a value");
        Assert.True(expected.AsSpan().SequenceEqual(actual),
            $"{path.Name}: [{string.Join(",", actual)}], expected [{string.Join(",", expected)}]");
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SetArgumentToNull_AfterAWriteThroughANullableView_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] array = [1, 2, 3];
            ClearedOptView? bag = new ClearedOptView { Items = array.AsMemory(1, 1) };
            path.Run(() => K.LaunchWriteViewThenClearKernel(ref bag, blockDimX: 1));
            AssertCleared(path, bag.HasValue, [1, 5, 3], array);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SetArgumentToNull_AfterAWriteThroughAnArrayOfANullableStruct_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] array = [1, 2, 3];
            ClearedOptBag? bag = new ClearedOptBag { Inner = new ClearedArrayBag { Items = array } };
            path.Run(() => K.LaunchWriteArrayThenClearKernel(ref bag, blockDimX: 1));
            AssertCleared(path, bag.HasValue, [1, 5, 3], array);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SetArgumentToNull_AfterAWriteThroughANullableViewOfConvertedElements_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var leaves = Enumerable.Range(1, 3).Select(static i => new ClearedLeaf { Tag = i }).ToArray();
            ClearedOptLeafView? bag = new ClearedOptLeafView { Items = leaves.AsMemory(1, 1) };
            path.Run(() => K.LaunchWriteConvertedViewThenClearKernel(ref bag, blockDimX: 1));
            AssertCleared(path, bag.HasValue, [1, 5, 3], leaves.Select(static l => l.Tag).ToArray());
        }
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void SetArgumentToNull_NothingHeldAtTheLaunch_ArgumentIsNull(bool hasValue)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ClearedOptView? bag = hasValue ? new ClearedOptView() : null;
            path.Run(() => K.LaunchClearKernel(ref bag, blockDimX: 1));
            AssertCleared(path, bag.HasValue, [], []);
        }
    }
}
