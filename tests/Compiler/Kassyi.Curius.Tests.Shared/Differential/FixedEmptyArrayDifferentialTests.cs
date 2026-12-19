#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// <c>fixed</c> over an array or a span without elements gives a null pointer on every path, as the C# standard defines
/// it, and the address of the first element otherwise (#2902). The expected values are written out from that definition
/// and checked against the kernel's own C# body.
/// </summary>
// mutant: __curius_pinned_data returns array.data for every length (the empty arrays and spans that have storage fail
// on native and CUDA; a null array, a default span and stackalloc are null already)
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class FixedEmptyArrayDifferentialTests
{
    private const int FirstIsNull = 1;
    private const int SecondIsNull = 2;
    private const int Equal = 4;

    private static int[]? Create(int length) =>
        length < 0 ? null : Enumerable.Range(1, length).ToArray();

    // Two arrays or views of these lengths, -1 for null: different objects, or one object twice
    private static int Expected(int xLength, int yLength, bool same)
    {
        var firstIsNull = xLength <= 0;
        var secondIsNull = yLength <= 0;
        return ((firstIsNull ? FirstIsNull : 0) | (secondIsNull ? SecondIsNull : 0) |
               (same || (firstIsNull && secondIsNull) ? Equal : 0)) + (firstIsNull ? 0 : 8) + (secondIsNull ? 0 : 8);
    }

    private static void AssertEveryPath(int expected, Action<int[]> call, Action<int[]> launch)
    {
        int[] o = [-1];
        call(o);
        Assert.Equal(expected, o[0]);

        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            o = [-1];
            path.Run(() => launch(o));
            Assert.True(expected == o[0], $"{path.Name}: expected {expected}, got {o[0]}");
        }
    }

    public static TheoryData<int, int, bool> Lengths => new()
    {
        { 0, 0, false }, { 0, 0, true }, { 0, -1, false }, { -1, 0, false }, { -1, -1, false },
        { 0, 2, false }, { 2, 0, false }, { 2, 2, false }, { 2, 2, true }
    };

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Lengths))]
    public void Fixed_TwoArrays_IsNullWithoutElements(int xLength, int yLength, bool same)
    {
        var x = Create(xLength);
        var y = same ? x : Create(yLength);
        AssertEveryPath(
            Expected(xLength, yLength, same),
            o => FixedEmptyArrayDifferentialKernels.ArrayKernel(x, y, o),
            o => FixedEmptyArrayDifferentialKernels.LaunchArrayKernel(x, y, o, blockDimX: 1));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Lengths))]
    public void Fixed_TwoArraysBesideARefArray_IsNullWithoutElements(int xLength, int yLength, bool same)
    {
        var x = Create(xLength);
        var y = same ? x : Create(yLength);
        AssertEveryPath(
            Expected(xLength, yLength, same),
            o =>
            {
                int[] r = [];
                FixedEmptyArrayDifferentialKernels.RefArrayKernel(x, y, ref r, o);
            },
            o =>
            {
                int[] r = [];
                FixedEmptyArrayDifferentialKernels.LaunchRefArrayKernel(x, y, ref r, o, blockDimX: 1);
            });
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Lengths))]
    public void Fixed_SpanAndReadOnlySpan_IsNullWithoutElements(int xLength, int yLength, bool same)
    {
        var x = Create(xLength);
        var y = same ? x : Create(yLength);
        AssertEveryPath(
            Expected(xLength, yLength, same),
            o => FixedEmptyArrayDifferentialKernels.SpanKernel(x, y, o),
            o => FixedEmptyArrayDifferentialKernels.LaunchSpanKernel(x, y, o, blockDimX: 1));
    }

    // The slice starts at element 1 of { 1, 2, 3 }, inside the array: an empty slice there has an address too
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, FirstIsNull | SecondIsNull | Equal)]
    [InlineData(2, Equal + 2 * 2 * 8)]
    public void Fixed_Slice_IsNullWithoutElements(int count, int expected)
    {
        int[] x = [1, 2, 3];
        AssertEveryPath(
            expected,
            o => FixedEmptyArrayDifferentialKernels.SliceKernel(x, count, o),
            o => FixedEmptyArrayDifferentialKernels.LaunchSliceKernel(x, count, o, blockDimX: 1));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Fixed_StackSpans_OnlyTheEmptyOneIsNull() =>
        AssertEveryPath(
            SecondIsNull + 5 * 8,
            static o => FixedEmptyArrayDifferentialKernels.StackKernel(o),
            static o => FixedEmptyArrayDifferentialKernels.LaunchStackKernel(o, blockDimX: 1));

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 2, true, FirstIsNull | SecondIsNull | Equal)]
    [InlineData(2, 0, true, Equal + 2 * 8)]
    [InlineData(2, 0, false, FirstIsNull | SecondIsNull | Equal)]
    [InlineData(0, 2, false, SecondIsNull + 8)]
    public void Fixed_ConditionalArray_IsNullWithoutElements(int xLength, int yLength, bool first, int expected)
    {
        var x = Create(xLength);
        var y = Create(yLength);
        AssertEveryPath(
            expected,
            o => FixedEmptyArrayDifferentialKernels.ConditionalKernel(x, y, first, o),
            o => FixedEmptyArrayDifferentialKernels.LaunchConditionalKernel(x, y, first, o, blockDimX: 1));
    }

    // mutant: the temporary of the conditional has no type and an initializer without a type is not pinned (the empty
    // cases fail on the native state machine build)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 2, true, 1)]
    [InlineData(2, 0, true, 8)]
    [InlineData(2, 0, false, 1)]
    [InlineData(0, 2, false, 8)]
    public void Fixed_ConditionalWithWarpVote_IsNullWithoutElements(int xLength, int yLength, bool first, int expected)
    {
        var x = Create(xLength);
        var y = Create(yLength);
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var o = new int[32];
            path.Run(() =>
                FixedEmptyArrayDifferentialKernels.LaunchWarpConditionalKernel(x, y, first, o, blockDimX: 32));
            Assert.True(o.All(v => v == expected), $"{path.Name}: expected {expected}, got {string.Join(",", o)}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Fixed_NullArrayAndDefaultSpan_AreNull() =>
        AssertEveryPath(
            FirstIsNull | SecondIsNull | Equal,
            static o => FixedEmptyArrayDifferentialKernels.NullKernel(o),
            static o => FixedEmptyArrayDifferentialKernels.LaunchNullKernel(o, blockDimX: 1));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Fixed_LocalArrayTwice_IsOneAddress() =>
        AssertEveryPath(
            Equal + 2 * 5 * 8,
            static o => FixedEmptyArrayDifferentialKernels.LocalArrayKernel(o),
            static o => FixedEmptyArrayDifferentialKernels.LaunchLocalArrayKernel(o, blockDimX: 1));

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 1)]
    [InlineData(2, 8)]
    public void Fixed_ReadOnlyArray_IsNullWithoutElements(int length, int expected)
    {
        var x = Enumerable.Range(1, length).ToArray();
        AssertEveryPath(
            expected,
            o => FixedEmptyArrayDifferentialKernels.ReadOnlyArrayKernel(x, o),
            o => FixedEmptyArrayDifferentialKernels.LaunchReadOnlyArrayKernel(x, o, blockDimX: 1));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(-1, 1)]
    [InlineData(0, 1)]
    [InlineData(2, 8)]
    public void Fixed_ArrayHeldByAStruct_IsNullWithoutElements(int length, int expected)
    {
        var holder = new FixedEmptyArrayHolder { Items = Create(length) };
        AssertEveryPath(
            expected,
            o => FixedEmptyArrayDifferentialKernels.HeldArrayKernel(holder, o),
            o => FixedEmptyArrayDifferentialKernels.LaunchHeldArrayKernel(holder, o, blockDimX: 1));
    }
}
