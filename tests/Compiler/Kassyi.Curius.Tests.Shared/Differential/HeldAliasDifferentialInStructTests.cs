#nullable enable
using System;
using Kassyi.Curius.Core;
using K = Kassyi.Curius.Tests.Shared.Differential.HeldAliasDifferentialInStructKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Launches in which an <c>in</c> struct that holds an array is an element of an <c>[In]</c> argument. The kernel's
/// writes to the element stay in the kernel; its writes into the array that the <c>in</c> struct holds reach the caller.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class HeldAliasDifferentialInStructTests
{
    // The tags of the caller's elements stay 1, 2, 3, 4: the elements are [In]
    private static void Run(HeldAliasRunner.BagLaunch launch, int[] observed, int[] data) =>
        HeldAliasRunner.RunBags(launch, observed, [1, 2, 3, 4], data);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThroughRefField_InElementOfAnInArray_BothSeeTheAssignedArray() =>
        Run(static (bags, seen) => K.LaunchInElementAndRefFieldKernel(
            in bags[0], bags, ref bags[0].Data, [9], seen, blockDimX: 1), [9, 9], [9, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThroughRefField_FirstOfTwoInElements_OnlyThatElementChanges() =>
        Run(static (bags, seen) => K.LaunchTwoInElementsAndRefFieldKernel(
            in bags[0], in bags[1], bags, ref bags[0].Data, [9], seen, blockDimX: 1), [9, 1, 1], [9, 1, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThroughRefField_SecondOfTwoInElements_OnlyThatElementChanges() =>
        Run(static (bags, seen) => K.LaunchTwoInElementsAndRefFieldKernel(
            in bags[0], in bags[1], bags, ref bags[1].Data, [9], seen, blockDimX: 1), [0, 9, 9], [0, 9, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThroughRefField_LastOfThreeInElements_OnlyThatElementChanges() =>
        Run(static (bags, seen) => K.LaunchThreeInElementsAndRefFieldKernel(in bags[0], in bags[1], in bags[2], bags,
            ref bags[2].Data, [9], seen, blockDimX: 1), [0, 1, 9, 9], [0, 1, 9, 3]);

    // The kernel also writes the array of an element outside the view, which only the [In] slice holds
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughReadOnlyMemoryHolder_InSliceAndInElement_TheCallerGetsTheWrite() =>
        Run(static (bags, seen) => K.LaunchReadOnlyMemoryInSliceAndInElementKernel(
            new HeldRefBagReadOnlyMemory { Bags = bags.AsMemory(1, 2) }, bags, in bags[1], seen, blockDimX: 1), [1],
            [0, 1, 102, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughTwoInStructs_ElementsOfOneInArray_TheCallerGetsBothWrites() =>
        Run(static (bags, seen) => K.LaunchTwoInElementsAndInArrayKernel(
            in bags[0], in bags[1], bags, seen, blockDimX: 1), [1, 12], [100, 1001, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughTwoInStructs_OneElementOfAnInArray_TheCallerGetsBothWrites() =>
        Run(static (bags, seen) => K.LaunchTwoInElementsAndInArrayKernel(
            in bags[1], in bags[1], bags, seen, blockDimX: 1), [12, 12], [0, 1101, 2, 3]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughRefReadonlyStruct_FirstElementOfAnInSlice_OnlyItsArrayReachesTheCaller() =>
        Run(static (bags, seen) => K.LaunchRefReadonlyElementAndInSliceKernel(
            in bags[1], bags.AsSpan(1, 2), seen, blockDimX: 1), [12, 101], [0, 101, 2, 3]);
}
