#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Core;
using K = Kassyi.Curius.Tests.Shared.Differential.HeldAliasHeldElementKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Launches in which views that only struct arguments hold are one memory of elements that the launcher converts. In C#
/// a write through one view is read through the other and reaches the caller's array.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class HeldAliasHeldElementTests
{
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughRefHolder_ElementOfTheSpanOfHolders_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
        {
            HeldRefBagMemory[] all = [new() { Bags = bags }];
            K.LaunchRefHolderAndHoldersKernel(ref all[0], all, seen, blockDimX: 1);
            Assert.True(all[0].Bags.Equals(bags.AsMemory()), "the view of the holder changed");
        }, [12, 102], [1, 12, 3, 4], [0, 1, 102, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_InHolderOfTheSameArray_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
        {
            HeldRefBagMemory[] all = [new() { Bags = bags }];
            K.LaunchInHoldersAndInHolderKernel(all, in all[0], seen, blockDimX: 1);
        }, [12], [1, 12, 3, 4], [0, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolder_SameVariableTwice_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
        {
            var holder = new HeldRefBagMemory { Bags = bags };
            K.LaunchTwoInHoldersKernel(in holder, in holder, seen, blockDimX: 1);
        }, [12], [1, 12, 3, 4], [0, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughFirstElement_SecondElementHoldsASliceOfTheSameArray_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
        {
            HeldRefBagMemory[] all = [new() { Bags = bags }, new() { Bags = bags.AsMemory(1, 2) }];
            K.LaunchHoldersKernel(all, seen, blockDimX: 1);
        }, [12, 103], [1, 12, 103, 4], [0, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughFirstStructField_SecondFieldOfTheSameStructType_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
        {
            var holder = new HeldRefBagMemory { Bags = bags };
            K.LaunchHolderPairKernel(new HeldRefBagMemoryPair { First = holder, Second = holder }, seen, blockDimX: 1);
        }, [12], [1, 12, 3, 4], [0, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_ReadOnlyViewOfTheSameArray_ArraysUnderTheViewGoBack() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchReadOnlyHolderAndInHoldersKernel(
            new HeldRefBagReadOnlyMemory { Bags = bags }, [new HeldRefBagMemory { Bags = bags }], seen, blockDimX: 1),
            [12, 102], [1, 2, 3, 4], [0, 1, 102, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughTwoTwins_TwoArrays_EachIsOneMemory() =>
        HeldAliasRunner.Run("1,12,3,4|1,2,103,4", [12, 103], static seen =>
        {
            var first = HeldAliasRunner.NewBags();
            var second = HeldAliasRunner.NewBags();
            var twin = new HeldRefBagMemoryTwin { First = first, Second = second };
            K.LaunchTwoTwinsKernel(twin, twin, seen, blockDimX: 1);
            return $"{HeldAliasRunner.Join(first.Select(static b => b.Tag))}|" +
                HeldAliasRunner.Join(second.Select(static b => b.Tag));
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughFirstRow_SecondRowOverlapsIt_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
            K.LaunchRowsKernel(
                new HeldRefBagRows { Rows = [bags.AsMemory(0, 3), bags.AsMemory(1, 3)] }, seen, blockDimX: 1),
            [12, 102], [1, 12, 3, 4], [0, 1, 102, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughSlice_RowOfTheSameArray_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
            K.LaunchRowsAndSliceKernel(
                new HeldRefBagRows { Rows = [bags.AsMemory(0, 3)] }, bags.AsSpan(1, 2), seen, blockDimX: 1),
            [12], [1, 12, 3, 4], [0, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInnerStruct_HeldArrayOfItsOuterStruct_WriteReachesTheCaller() =>
        HeldAliasRunner.Run("11,2|100,1", [2, 100], static seen =>
        {
            HeldRefBagOuter[] outers =
            [
                new() { Bag = new HeldRefBag { Data = [0], Tag = 1 } },
                new() { Bag = new HeldRefBag { Data = [1], Tag = 2 } },
            ];
            K.LaunchOuterHolderAndInnerKernel(
                new HeldRefBagOuterHolder { Outers = outers }, ref outers[0].Bag, seen, blockDimX: 1);
            return $"{HeldAliasRunner.Join(outers.Select(static o => o.Bag.Tag))}|" +
                HeldAliasRunner.Join(outers.Select(static o => o.Bag.Data[0]));
        });
}
