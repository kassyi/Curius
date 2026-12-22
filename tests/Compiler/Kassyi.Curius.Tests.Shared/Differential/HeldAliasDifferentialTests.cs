#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Core;
using K = Kassyi.Curius.Tests.Shared.Differential.HeldAliasDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Launches in which a field of a struct argument and another argument or field are one array of elements that the
/// launcher converts (elements that hold arrays, elements of auto layout). In C# they are one memory, so what the kernel
/// writes through one is read through the other and reaches the caller's array.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class HeldAliasDifferentialTests
{
    private delegate void RefLaunch(HeldRefBag[] bags, int[] observed);

    private delegate void AutoLaunch(HeldAutoLeaf[] leaves, int[] observed);

    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    private static HeldRefBag[] NewBags() =>
        Enumerable.Range(0, 4).Select(static i => new HeldRefBag { Data = [i], Tag = i + 1 }).ToArray();

    // Runs the launch on every path over the tags 1, 2, 3, 4 and compares them and what the kernel observed
    private static void RunRef(RefLaunch launch, int[] tags, int[] observed, int[]? data = null)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bags = NewBags();
            var arrays = bags.Select(static b => b.Data).ToArray();
            var seen = new int[observed.Length];
            path.Run(() => launch(bags, seen));

            AssertValues(path, "observed", observed, seen);
            AssertValues(path, "tags", tags, bags.Select(static b => b.Tag).ToArray());
            AssertValues(path, "data", data ?? [0, 1, 2, 3], arrays.Select(static a => a[0]).ToArray());
            Assert.True(bags.Select(static b => b.Data).SequenceEqual(arrays), $"{path.Name}: a Data field changed");
        }
    }

    private static void RunAuto(AutoLaunch launch, int[]? tags = null)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var leaves = Enumerable.Range(1, 4).Select(static i => new HeldAutoLeaf { Tag = i }).ToArray();
            var seen = new int[2];
            path.Run(() => launch(leaves, seen));

            AssertValues(path, "observed", [12, 103], seen);
            AssertValues(path, "tags", tags ?? [1, 12, 103, 4], leaves.Select(static l => l.Tag).ToArray());
        }
    }

    private static void AssertValues(DiffPathRunner path, string what, int[] expected, int[] actual) =>
        Assert.True(expected.AsSpan().SequenceEqual(actual),
            $"{path.Name}: {what}=[{string.Join(",", actual)}], expected [{string.Join(",", expected)}]");

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_ArrayFieldOfElementsWithArrays_OneMemory() =>
        RunRef(static (bags, seen) => K.LaunchRefArrayFieldAndSliceKernel(
            new HeldRefBagHolder { Bags = bags, Tag = 1 }, bags.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 12, 103, 4], [12, 103]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_MemoryFieldOfElementsWithArrays_OneMemory() =>
        RunRef(static (bags, seen) => K.LaunchRefMemoryFieldAndSliceKernel(
            new HeldRefBagMemory { Bags = bags }, bags.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 12, 103, 4], [12, 103]);

    // The view starts inside its array, so its address is not the array's
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_MemoryFieldAtAnOffset_OneMemory() =>
        RunRef(static (bags, seen) => K.LaunchRefMemoryFieldAndSliceKernel(
            new HeldRefBagMemory { Bags = bags.AsMemory(1) }, bags.AsSpan(2, 2), seen, blockDimX: 1),
            [1, 2, 13, 104], [13, 104]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_SegmentFieldOfElementsWithArrays_OneMemory() =>
        RunRef(static (bags, seen) => K.LaunchRefSegmentFieldAndSliceKernel(
            new HeldRefBagSegment { Bags = bags }, bags.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 12, 103, 4], [12, 103]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_ReadOnlyMemoryFieldOfElementsWithArrays_FieldSeesTheWrites() =>
        RunRef(static (bags, seen) => K.LaunchRefReadOnlyMemoryFieldAndSliceKernel(
            new HeldRefBagReadOnlyMemory { Bags = bags }, bags.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 12, 103, 4], [12, 103]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughRefElement_ArrayFieldOfElementsWithArrays_OneMemory() =>
        RunRef(static (bags, seen) => K.LaunchRefArrayFieldAndRefElementKernel(
            new HeldRefBagHolder { Bags = bags }, ref bags[1], seen, blockDimX: 1),
            [1, 112, 3, 4], [12, 112]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSecondField_SameArrayOfElementsWithArrays_OneMemory() =>
        RunRef(static (bags, seen) => K.LaunchTwoRefArrayFieldsKernel(
            new HeldRefBagTwin { First = bags, Second = bags }, seen, blockDimX: 1),
            [1, 12, 103, 4], [12, 103]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_ArrayFieldAndSlice_OneCopyThatTheCallerNeverSees() =>
        RunRef(static (bags, seen) => K.LaunchInRefArrayFieldAndInSliceKernel(
            [new HeldRefBagHolder { Bags = bags }], bags.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 2, 3, 4], [12, 102]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_MemoryFieldAndSlice_OneCopyThatTheCallerNeverSees() =>
        RunRef(static (bags, seen) => K.LaunchInRefMemoryFieldAndInSliceKernel(
            [new HeldRefBagMemory { Bags = bags }], bags.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 2, 3, 4], [12, 102]);

    // The field and the slice are apart: each is converted on its own, as before
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughSlice_OfAnotherArray_LeavesTheFieldAlone() =>
        RunRef(static (bags, seen) =>
        {
            var others = NewBags();
            K.LaunchRefArrayFieldAndSliceKernel(
                new HeldRefBagHolder { Bags = bags }, others.AsSpan(1, 2), seen, blockDimX: 1);
            Assert.Equal([1, 2, 103, 4], others.Select(static b => b.Tag));
        }, [1, 12, 3, 4], [2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignElementArray_ThroughTheSlice_TheCallerGetsTheAssignedArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bags = NewBags();
            int[] other = [7, 8];
            var seen = new int[1];
            path.Run(() => K.LaunchRefArrayFieldAndAssignedElementArrayKernel(
                new HeldRefBagHolder { Bags = bags }, bags.AsSpan(1, 2), other, seen, blockDimX: 1));

            Assert.True(ReferenceEquals(bags[1].Data, other), $"{path.Name}: bags[1].Data is not the assigned array");
            AssertValues(path, "other", [7, 8], other);
            AssertValues(path, "bags[2].Data", [2], bags[2].Data);
            AssertValues(path, "tags", [1, 2, 103, 4], bags.Select(static b => b.Tag).ToArray());
            AssertValues(path, "observed", [103], seen);
        }
    }

    // No argument has the element type of the two views, so the launcher has no conversion of the memory they share: it
    // reports the overlap instead of giving each view a copy of its own
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void OverlapOfTwoMemoryFields_ElementsWithArrays_ThrowsNotSupported()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bags = NewBags();
            var exception = Assert.Throws<NotSupportedException>(() => path.Run(() => K.LaunchTwoRefMemoryFieldsKernel(
                new HeldRefBagMemoryTwin { First = bags, Second = bags }, new int[2], blockDimX: 1)));

            Assert.Contains("converted between the host and device layouts", exception.Message,
                StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_ArrayFieldOfAutoLayoutElements_OneMemory() =>
        RunAuto(static (leaves, seen) => K.LaunchAutoArrayFieldAndSliceKernel(
            new HeldAutoLeafHolder { Leaves = leaves }, leaves.AsSpan(1, 2), seen, blockDimX: 1));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_MemoryFieldOfAutoLayoutElements_OneMemory() =>
        RunAuto(static (leaves, seen) => K.LaunchAutoMemoryFieldAndSliceKernel(
            new HeldAutoLeafMemory { Leaves = leaves }, leaves.AsSpan(1, 2), seen, blockDimX: 1));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughArray_FieldHoldsTheSameArrayOfAutoLayoutElements_OneMemory() =>
        RunAuto(static (leaves, seen) => K.LaunchAutoArrayFieldAndArrayKernel(
            new HeldAutoLeafHolder { Leaves = leaves }, leaves, seen, blockDimX: 1));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_AutoArrayFieldAndSlice_OneCopyThatTheCallerNeverSees() =>
        RunAuto(static (leaves, seen) => K.LaunchInAutoArrayFieldAndInSliceKernel(
            [new HeldAutoLeafHolder { Leaves = leaves }], leaves.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 2, 3, 4]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_SliceBeforeAutoArrayField_OneCopyThatTheCallerNeverSees() =>
        RunAuto(static (leaves, seen) => K.LaunchInAutoSliceAndInArrayFieldKernel(
            leaves.AsSpan(1, 2), [new HeldAutoLeafHolder { Leaves = leaves }], seen, blockDimX: 1),
            [1, 2, 3, 4]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSecondField_SameArrayOfAutoLayoutElements_OneMemory() =>
        RunAuto(static (leaves, seen) => K.LaunchTwoAutoArrayFieldsKernel(
            new HeldAutoLeafTwin { First = leaves, Second = leaves }, seen, blockDimX: 1));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_NullableMemoryFieldAndSlice_OneCopyThatTheCallerNeverSees() =>
        RunRef(static (bags, seen) => K.LaunchInRefOptMemoryFieldAndInSliceKernel(
            [new HeldRefBagOptMemory { Bags = bags.AsMemory() }], bags.AsSpan(1, 2), seen, blockDimX: 1),
            [1, 2, 3, 4], [12, 102]);

    // The in argument is the first element, at the address of the array itself, or an element inside the array
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolder_InElementOfTheSameArray_OneCopyThatTheCallerNeverSees(int index) =>
        RunRef((bags, seen) => K.LaunchInRefArrayFieldAndInElementKernel(
            [new HeldRefBagHolder { Bags = bags }], in bags[index], index, seen, blockDimX: 1),
            [1, 2, 3, 4], [index + 11]);

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInArray_InElementOfTheSameArray_OneCopyThatTheCallerNeverSees(int index) =>
        RunRef((bags, seen) => K.LaunchInRefArrayAndInElementKernel(
            bags, in bags[index], index, seen, blockDimX: 1),
            [1, 2, 3, 4], [index + 11]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInElement_ArrayThatTheElementHolds_TheCallerGetsTheWrite() =>
        RunRef(static (bags, seen) => K.LaunchInRefArrayFieldAndWrittenInElementKernel(
            [new HeldRefBagHolder { Bags = bags }], in bags[1], seen, blockDimX: 1),
            [1, 2, 3, 4], [101], [0, 101, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolder_InElementOfAutoLayout_OneCopyThatTheCallerNeverSees()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var leaves = Enumerable.Range(1, 4).Select(static i => new HeldAutoLeaf { Tag = i }).ToArray();
            var seen = new int[1];
            path.Run(() => K.LaunchInAutoArrayFieldAndInElementKernel(
                [new HeldAutoLeafHolder { Leaves = leaves }], in leaves[1], seen, blockDimX: 1));

            AssertValues(path, "observed", [12], seen);
            AssertValues(path, "tags", [1, 2, 3, 4], leaves.Select(static l => l.Tag).ToArray());
        }
    }

    // The in argument is a field of an element, so no element type covers the memory that both arguments share
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void OverlapOfArrayField_InFieldOfAnElement_ThrowsNotSupported()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bags = NewBags();
            var exception = Assert.Throws<NotSupportedException>(() => path.Run(() => K.LaunchRefArrayFieldAndInTagKernel(
                new HeldRefBagHolder { Bags = bags }, in bags[0].Tag, new int[1], blockDimX: 1)));

            Assert.Contains("'tag'", exception.Message, StringComparison.Ordinal);
        }
    }
}
