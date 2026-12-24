#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Core;
using K = Kassyi.Curius.Tests.Shared.Differential.HeldAliasValueHolderKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Launches in which a struct passed by value holds the memory of another argument. In C# they are one memory: a write
/// through one is read through the other, also when the launcher copies the other argument.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class HeldAliasValueHolderTests
{
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_HolderByValueOfTheSameBags_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchBagHolderAndInHoldersKernel(
            new HeldRefBagHolder { Bags = bags }, [new HeldRefBagHolder { Bags = bags }], seen, blockDimX: 1),
            [11], [11, 2, 3, 4], [0, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInHolders_HolderByValueOfTheSameInts_OneMemory() =>
        HeldAliasRunner.Run("11,2", [11], static seen =>
        {
            int[] items = [1, 2];
            K.LaunchIntHolderAndInHoldersKernel(
                new HeldIntHolder { Items = items }, [new HeldIntHolder { Items = items }], seen, blockDimX: 1);
            return HeldAliasRunner.Join(items);
        });

    // The view covers elements 0 to 2 and the slice 1 to 3: only the arrays under the view reach the caller
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInSlice_ReadOnlyMemoryFieldOfElementsWithArrays_ArraysUnderTheFieldGoBack() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchReadOnlyBagsAndInSliceKernel(
            new HeldRefBagReadOnlyMemory { Bags = bags.AsMemory(0, 3) }, bags.AsSpan(1, 3), seen, blockDimX: 1),
            [12, 111], [1, 2, 3, 4], [0, 111, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInSlice_ReadOnlyMemoryFieldOfInts_FieldSeesTheWrite() =>
        HeldAliasRunner.Run("1,2,3,4", [12], static seen =>
        {
            int[] items = [1, 2, 3, 4];
            K.LaunchReadOnlyIntsAndInSliceKernel(
                new HeldIntReadOnlyMemory { Items = items }, items.AsSpan(1, 2), seen, blockDimX: 1);
            return HeldAliasRunner.Join(items);
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughInSlice_ReadOnlyMemoryFieldOfAutoLayoutElements_FieldSeesTheWrite() =>
        HeldAliasRunner.Run("1,2,3", [12], static seen =>
        {
            var leaves = Enumerable.Range(1, 3).Select(static i => new HeldAutoLeaf { Tag = i }).ToArray();
            K.LaunchReadOnlyLeavesAndInSliceKernel(
                new HeldAutoLeafReadOnlyMemory { Leaves = leaves }, leaves.AsSpan(1, 2), seen, blockDimX: 1);
            return HeldAliasRunner.Join(leaves.Select(static l => l.Tag));
        });

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughReadOnlyMemoryField_ArrayOfAnElement_TheCallerGetsTheWrite() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchReadOnlyBagsInSliceAndInElementKernel(
            new HeldRefBagReadOnlyMemory { Bags = bags }, bags, in bags[1], seen, blockDimX: 1),
            [1], [1, 2, 3, 4], [0, 1, 102, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughFirstField_SecondFieldNamesTheTupleElementsDifferently_OneMemory() =>
        HeldAliasRunner.Run("11,102", [11], static seen =>
        {
            (byte A, int B)[] pairs = [(1, 1), (2, 2)];
            K.LaunchTupleTwinKernel(new HeldTupleTwin { First = pairs, Second = pairs }, seen, blockDimX: 1);
            return HeldAliasRunner.Join(pairs.Select(static p => p.B));
        });

    // The kernel sees its write through the slice; a ReadOnlyMemory<T> is never copied back to the caller
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughPinnedField_ReadOnlySliceOfTheSameArray_SliceSeesTheWrite() =>
        HeldAliasRunner.Run("1,2,3,4,5", [99], static seen =>
        {
            int[] items = [1, 2, 3, 4, 5];
            K.LaunchPinnedFieldAndReadOnlySliceKernel(new HeldIntReadOnlyMemory { Items = items.AsMemory(1, 4) },
                items.AsSpan(0, 4), seen, gridDimX: 1, blockDimX: 1);
            return HeldAliasRunner.Join(items);
        });
}
