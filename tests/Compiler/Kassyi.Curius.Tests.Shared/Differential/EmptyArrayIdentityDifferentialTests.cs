#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An empty array argument keeps its identity on every path: two different empty arrays are unequal in the kernel, one
/// array passed twice is equal to itself, and neither is <see langword="null"/>. The oracle is C#'s <c>==</c> on the
/// same arguments.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class EmptyArrayIdentityDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    private static int[]? Create(int length) => length < 0 ? null : new int[length];

    // A length of -1 is a null array
    // mutant: ArraySharingPlan.SeparatesEmptyArguments is HasSlots alone (two empty arrays compare equal on CUDA)
    // mutant: WriteEmptyArrayFolding returns without a slot (one empty array passed twice compares unequal on CUDA)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 0, false)]
    [InlineData(0, 0, true)]
    [InlineData(0, 2, false)]
    [InlineData(2, 2, false)]
    [InlineData(2, 2, true)]
    [InlineData(-1, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(-1, -1, false)]
    public void Compare_TwoArguments_MatchesCSharp(int xLength, int yLength, bool same)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var x = Create(xLength);
            var y = same ? x : Create(yLength);
            int[] o = [-1];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchCompareKernel(x, y, o, blockDimX: 1));
            Assert.True(o[0] == (x == y ? 1 : 0), $"{path.Name}: got {o[0]}, C# gives {x == y}");
        }
    }

    // Not only neighbours: x and z are apart, with an array of another type between them
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CompareThree_EmptyArguments_MatchesCSharp(bool sameFirstAndLast, bool nullFirst)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var x = nullFirst ? null : new int[0];
            var other = new float[0];
            var y = new int[0];
            var z = sameFirstAndLast ? x : new int[0];
            int[] o = [-1];
            path.Run(() =>
                EmptyArrayIdentityDifferentialKernels.LaunchCompareThreeKernel(x, other, y, z, o, blockDimX: 1));
            var expected = (x == y ? 1 : 0) | (y == z ? 2 : 0) | (x == z ? 4 : 0) | (x == null ? 16 : 0);
            Assert.True(o[0] == expected, $"{path.Name}: got {o[0]}, C# gives {expected}");
        }
    }

    // mutant: WriteEmptyArrayFolding returns without a slot (one empty array passed twice compares unequal on CUDA)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareIn_EmptyArguments_MatchesCSharp(bool same)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var x = new int[0];
            var y = same ? x : new int[0];
            var result = Array.Empty<int>();
            path.Run(() => result = EmptyArrayIdentityDifferentialKernels.LaunchCompareInKernel(x, y, blockDimX: 1));
            Assert.True(result is [var got] && got == (same ? 1 : 0),
                $"{path.Name}: got [{string.Join(", ", result)}], C# gives {same}");
        }
    }
}
