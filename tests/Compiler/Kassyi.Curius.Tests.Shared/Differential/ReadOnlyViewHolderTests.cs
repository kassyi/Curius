#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Core;
using K = Kassyi.Curius.Tests.Shared.Differential.ReadOnlyViewHolderKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Launches whose arguments hold read-only views. The kernel cannot write the elements of such a view, but it can clear
/// the field that holds it, and it can write or replace an array that an element holds: the caller sees both, as in C#.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.Boundary)]
public sealed class ReadOnlyViewHolderTests
{
    private static readonly int[] _other = [42];

    private delegate void LeafLaunch(ViewedLeaf[] leaves, int[] observed);

    private static ViewedLeaf[] NewLeaves() =>
        [new() { Tag = 1, Extra = [1] }, new() { Tag = 2, Extra = [2] }, new() { Tag = 3, Extra = [3] }];

    private static string Show(ViewedLeaf[] leaves) =>
        HeldAliasRunner.Join(leaves.Select(static l => l.Tag)) + "|" +
        HeldAliasRunner.Join(leaves.Select(static l => l.Extra[0]));

    // The kernel adds 100 to the array of the second element
    private static void RunWrite(LeafLaunch launch) =>
        HeldAliasRunner.Run("1,2,3|1,102,3", [102], seen =>
        {
            var leaves = NewLeaves();
            launch(leaves, seen);
            return Show(leaves);
        });

    private static void RunSpan(string after, Action<ViewedLeaf[]> launch) =>
        HeldAliasRunner.Run(after, [], _ =>
        {
            var leaves = NewLeaves();
            launch(leaves);
            return Show(leaves);
        });

    // The kernel gives the second element the array other
    private static void RunReplace(string after, Action<ViewedLeaf[], int[]> launch) =>
        HeldAliasRunner.Run(after + "|True", [], _ =>
        {
            var leaves = NewLeaves();
            int[] other = [.. _other];
            launch(leaves, other);
            return Show(leaves) + "|" + ReferenceEquals(leaves[1].Extra, other);
        });

    [SkippableFact]
    public void ClearStruct_ReadOnlyMemoryField_IsEmpty() =>
        HeldAliasRunner.Run("0,0", [7], static seen =>
        {
            var h = new ReadOnlyValues { Items = new[] { 7, 2 }, N = 1 };
            K.LaunchClearValuesKernel(ref h, seen, blockDimX: 1);
            return $"{h.N},{h.Items.Length}";
        });

    [SkippableFact]
    public void ClearField_ReadOnlyMemoryField_IsEmpty() =>
        HeldAliasRunner.Run("1,0", [7], static seen =>
        {
            var h = new ReadOnlyValues { Items = new[] { 7, 2 }, N = 1 };
            K.LaunchClearViewOnlyKernel(ref h, seen, blockDimX: 1);
            return $"{h.N},{h.Items.Length}";
        });

    [SkippableFact]
    public void KeepField_ReadOnlyMemorySlice_KeepsTheView() =>
        HeldAliasRunner.Run("6,2,True", [7], static seen =>
        {
            int[] values = [1, 7, 2, 3];
            ReadOnlyMemory<int> view = values.AsMemory(1, 2);
            var h = new ReadOnlyValues { Items = view, N = 1 };
            K.LaunchKeepValuesKernel(ref h, seen, blockDimX: 1);
            return $"{h.N},{h.Items.Length},{h.Items.Equals(view)}";
        });

    // C# gives the caller the other view, as the managed path does. The launchers of the native library and the device
    // cannot find it yet and report that: the caller never silently keeps the view from before the launch
    [SkippableFact]
    public void ReplaceField_ReadOnlyMemoryOfTheSameLength_IsGivenBackOrReported() =>
        HeldAliasRunner.Run("True", [], static _ =>
        {
            var h = new ReadOnlyValues { Items = new[] { 7, 2 }, N = 1 };
            var other = new ReadOnlyValues { Items = new[] { 8, 3 }, N = 2 };
            var error = Record.Exception(() => K.LaunchReplaceViewKernel(ref h, in other, blockDimX: 1));
            return $"{(error is null ? h.Items.Equals(other.Items) : error is InvalidOperationException)}";
        });

    [SkippableFact]
    public void KeepField_ReadOnlyMemoryOfAString_KeepsTheView() =>
        HeldAliasRunner.Run("6,bc", ['c'], static seen =>
        {
            var h = new ReadOnlyText { Text = "abcd".AsMemory(1, 2), N = 1 };
            K.LaunchKeepTextKernel(ref h, seen, blockDimX: 1);
            return $"{h.N},{h.Text}";
        });

    [SkippableFact]
    public void ReplaceField_ReadOnlyMemoryOfAString_IsGivenBackOrReported() =>
        HeldAliasRunner.Run("True", [], static _ =>
        {
            var h = new ReadOnlyText { Text = "abcd".AsMemory(1, 2), N = 1 };
            var other = new ReadOnlyText { Text = "xyz".AsMemory(1, 2), N = 2 };
            var error = Record.Exception(() => K.LaunchReplaceTextKernel(ref h, in other, blockDimX: 1));
            return $"{(error is null ? h.Text.Equals(other.Text) : error is InvalidOperationException)}";
        });

    [SkippableFact]
    public void ClearStruct_GetOnlyProperty_IsEmpty() =>
        HeldAliasRunner.Run("0,0", [7], static seen =>
        {
            var h = new GetOnlyValues(new[] { 7, 2 }, 1);
            K.LaunchClearGetOnlyKernel(ref h, seen, blockDimX: 1);
            return $"{h.N},{h.Items.Length}";
        });

    [SkippableFact]
    public void ClearStruct_ImmutableArrayField_IsDefault() =>
        HeldAliasRunner.Run("0,True", [7], static seen =>
        {
            var h = new ImmutableValues { Items = [7, 2], N = 1 };
            K.LaunchClearImmutableKernel(ref h, seen, blockDimX: 1);
            return $"{h.N},{h.Items.IsDefault}";
        });

    [SkippableFact]
    public void ClearField_OptionalReadOnlyMemory_IsNull() =>
        HeldAliasRunner.Run("1,False", [7], static seen =>
        {
            var h = new OptionalReadOnlyValues { Items = new[] { 7, 2 }, N = 1 };
            K.LaunchClearOptionalKernel(ref h, seen, blockDimX: 1);
            return $"{h.N},{h.Items.HasValue}";
        });

    [SkippableFact]
    public void AssignOptionalStruct_ReadOnlyMemoryField_IsEmpty() =>
        HeldAliasRunner.Run("3,0", [7], static seen =>
        {
            ReadOnlyValues? h = new ReadOnlyValues { Items = new[] { 7, 2 }, N = 1 };
            K.LaunchClearInnerOfOptionalKernel(ref h, seen, blockDimX: 1);
            return $"{h?.N},{h?.Items.Length}";
        });

    [SkippableFact]
    public void ClearInner_ReadOnlyMemoryField_IsEmpty() =>
        HeldAliasRunner.Run("4,0,0", [7], static seen =>
        {
            var h = new NestedReadOnlyValues { Id = 4, Inner = new() { Items = new[] { 7, 2 }, N = 1 } };
            K.LaunchClearNestedKernel(ref h, seen, blockDimX: 1);
            return $"{h.Id},{h.Inner.N},{h.Inner.Items.Length}";
        });

    [SkippableFact]
    public void ClearElement_ReadOnlyMemoryField_IsEmpty() =>
        HeldAliasRunner.Run("1,1,0,0", [7], static seen =>
        {
            ReadOnlyValues[] h = [new() { Items = new[] { 5 }, N = 1 }, new() { Items = new[] { 7, 2 }, N = 2 }];
            K.LaunchClearElementKernel(h, seen, blockDimX: 1);
            return $"{h[0].N},{h[0].Items.Length},{h[1].N},{h[1].Items.Length}";
        });

    [SkippableFact]
    public void WriteHeldArray_ReadOnlyMemoryByValue_ReachesTheCaller() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindViewKernel(new ReadOnlyLeaves { Leaves = l }, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlyMemoryIn_ReachesTheCaller() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindViewOfInKernel(new ReadOnlyLeaves { Leaves = l }, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlyMemoryClearedAfterwards_ReachesTheCaller() =>
        RunWrite(static (l, o) =>
        {
            var h = new ReadOnlyLeaves { Leaves = l };
            K.LaunchWriteBehindClearedViewKernel(ref h, o, blockDimX: 1);
            Assert.Equal(0, h.Leaves.Length);
        });

    [SkippableFact]
    public void WriteHeldArray_ImmutableArray_ReachesTheCaller() =>
        RunWrite(static (l, o) =>
            K.LaunchWriteBehindImmutableKernel(new ImmutableLeaves { Leaves = [.. l] }, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_OptionalReadOnlyMemory_ReachesTheCaller() =>
        RunWrite(static (l, o) =>
            K.LaunchWriteBehindOptionalKernel(new OptionalReadOnlyLeaves { Leaves = l }, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlyMemoryOfElement_ReachesTheCaller() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindElementKernel([new() { Leaves = l }], o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlySpanArgument_ReachesTheCaller() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindSpanKernel(l, o, blockDimX: 1));

    [SkippableFact]
    public void IncrementHeldArray_ReadOnlySpanArgument_ReachesTheCaller() =>
        RunSpan("1,2,3|1,3,3", static l => K.LaunchIncrementBehindSpanKernel(l, blockDimX: 1));

    [SkippableFact]
    public void DecrementHeldArray_ReadOnlySpanArgument_ReachesTheCaller() =>
        RunSpan("1,2,3|1,1,3", static l => K.LaunchDecrementBehindSpanKernel(l, blockDimX: 1));

    [SkippableFact]
    public void DeconstructIntoHeldArrays_ReadOnlySpanArgument_ReachesTheCaller() =>
        RunSpan("1,2,3|5,6,3", static l => K.LaunchDeconstructBehindSpanKernel(l, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlyMemoryArgument_ReachesTheCaller() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindMemoryKernel(l, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArrays_TwoReadOnlyViewsOfOneArray_BothReachTheCaller() =>
        HeldAliasRunner.Run("1,2,3|1001,102,3", [1001], static seen =>
        {
            var leaves = NewLeaves();
            K.LaunchWriteBehindTwoViewsKernel(new() { Leaves = leaves }, new() { Leaves = leaves }, seen, blockDimX: 1);
            return Show(leaves);
        });

    [SkippableFact]
    public void ReplaceHeldArray_BehindReadOnlyMemory_CallerGetsTheArray() =>
        RunReplace("9,2,3|1,42,3", static (l, other) =>
            K.LaunchReplaceBehindViewKernel(
                new ReadOnlyBranches { Branches = new[] { new ViewedBranch { Leaves = l } } }, other, blockDimX: 1));

    [SkippableFact]
    public void ReplaceHeldArray_BehindReadOnlySpanArgument_CallerGetsTheArray() =>
        RunReplace("9,2,3|1,42,3", static (l, other) =>
            K.LaunchReplaceBehindSpanKernel(new[] { new ViewedBranch { Leaves = l } }, other, blockDimX: 1));

    [SkippableFact]
    public void ReplaceHeldArray_ThroughMemoryByValue_CallerGetsTheArray() =>
        RunReplace("1,2,3|1,42,3", static (l, other) =>
            K.LaunchReplaceThroughMemoryKernel(new WritableLeaves { Leaves = l }, other, blockDimX: 1));

    [SkippableFact]
    public void ReplaceHeldArray_ThroughMemoryOfElement_CallerGetsTheArray() =>
        RunReplace("1,2,3|1,42,3", static (l, other) =>
            K.LaunchReplaceThroughMemoryOfElementKernel([new() { Leaves = l }], other, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_InReadOnlySpanArgument_StaysInTheKernel() =>
        HeldAliasRunner.Run("1,2,3|1,2,3", [102], static seen =>
        {
            var leaves = NewLeaves();
            K.LaunchWriteBehindInSpanKernel(leaves, seen, blockDimX: 1);
            return Show(leaves);
        });

    [SkippableFact]
    public void WriteHeldArray_ReadOnlySpanBesideTheArray_IsOneMemory() =>
        HeldAliasRunner.Run("1,2,3|1,1102,3", [1102], static seen =>
        {
            var leaves = NewLeaves();
            K.LaunchWriteBehindSpanBesideArrayKernel(leaves, leaves[1].Extra, seen, blockDimX: 1);
            return Show(leaves);
        });

    [SkippableFact]
    public void ReadHeldArray_ReadOnlySpanBesideTheArray_SeesTheWrite() =>
        RunWrite(static (l, o) => K.LaunchReadBehindSpanBesideArrayKernel(l, l[1].Extra, o, blockDimX: 1));

    // The array is the caller's through the span, which is not [In]
    [SkippableFact]
    public void ReadHeldArray_ReadOnlySpanBesideTheInArray_SeesTheWrite() =>
        RunWrite(static (l, o) => K.LaunchReadBehindSpanBesideInArrayKernel(l, l[1].Extra, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlySpanBesideAnInSliceOfIt_IsOneMemory() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindSpanBesideInSliceKernel(l, l[1].Extra.AsSpan(), o, blockDimX: 1));

    [SkippableFact]
    public void WriteInSliceOfHeldArray_BesideReadOnlySpan_IsOneMemory() =>
        RunWrite(static (l, o) => K.LaunchWriteInSliceBesideSpanKernel(l, l[1].Extra.AsSpan(), o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlySpanBesideAnInSliceOfTheLeaves_IsOneMemory() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindSpanBesideInLeafSliceKernel(l, l.AsSpan(1), o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlySpanBesideTheInLeaves_IsOneMemory() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindSpanBesideInLeavesKernel(l, l, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_ReadOnlyMemoryBesideTheInSlice_IsOneMemory() =>
        RunWrite(static (l, o) =>
            K.LaunchWriteBehindViewBesideInSliceKernel(new ReadOnlyLeaves { Leaves = l }, l, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldArray_TwoLevelsBehindReadOnlySpan_ReachesTheCaller() =>
        RunWrite(static (l, o) =>
            K.LaunchWriteTwoLevelsBehindSpanKernel(new[] { new ViewedBranch { Leaves = l } }, o, blockDimX: 1));

    [SkippableFact]
    public void WriteHeldElements_ReadOnlySpanBesideAnInSliceOfThem_IsOneMemory() =>
        HeldAliasRunner.Run("1,102,3|1,102,3", [102, 102], static seen =>
        {
            var leaves = NewLeaves();
            K.LaunchWriteTwoLevelsBesideInSliceKernel(new[] { new ViewedBranch { Leaves = leaves } }, leaves.AsSpan(1),
                seen, blockDimX: 1);
            return Show(leaves);
        });

    [SkippableFact]
    public void WriteHeldArray_TwoLevelsBehindReadOnlyMemory_ReachesTheCaller() =>
        RunWrite(static (l, o) =>
            K.LaunchWriteTwoLevelsBehindViewKernel(
                new ReadOnlyBranches { Branches = new[] { new ViewedBranch { Leaves = l } } }, o, blockDimX: 1));

    [SkippableTheory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void DescribeSpan_EmptyOrNullArrays_AreKept(int count, int isNull) =>
        HeldAliasRunner.Run(count == 2 ? "null,102" : count == 1 ? "null" : "", [count, isNull], seen =>
        {
            ViewedLeaf[] leaves = [new() { Extra = null! }, new() { Extra = [2] }]; // The kernel tests for null
            leaves = leaves[..count];
            K.LaunchDescribeSpanKernel(leaves, seen, blockDimX: 1);
            return string.Join(",", leaves.Select(static l => l.Extra is null ? "null" : $"{l.Extra[0]}"));
        });

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearStruct_EmptyOrDefaultView_IsDefault(bool overAnArray) =>
        HeldAliasRunner.Run("True", [0], seen =>
        {
            var h = new ReadOnlyLeaves { Leaves = overAnArray ? NewLeaves().AsMemory(1, 0) : default };
            K.LaunchDescribeViewKernel(ref h, seen, blockDimX: 1);
            return $"{h.Leaves.Equals(default)}";
        });

    [SkippableFact]
    public void ReadHeldArray_ReadOnlySpanArgument_KeepsTheArray() =>
        HeldAliasRunner.Run("1,2,3|1,2,3", [2], static seen =>
        {
            var leaves = NewLeaves();
            K.LaunchReadBehindSpanKernel(leaves, seen, blockDimX: 1);
            return Show(leaves);
        });

    [SkippableFact]
    public void WriteHeldArray_TwoReadOnlySpansOfTheLeaves_IsOneMemory() =>
        RunWrite(static (l, o) => K.LaunchWriteBehindSpanBesideSpanKernel(l, l, o, blockDimX: 1));
}
