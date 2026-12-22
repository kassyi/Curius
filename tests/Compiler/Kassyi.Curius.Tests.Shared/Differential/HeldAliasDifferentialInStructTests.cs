#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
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
    private delegate void Launch(HeldRefBag[] bags, int[] observed);

    // Runs the launch on every path over the tags 1, 2, 3, 4 and the data 0, 1, 2, 3 and reports every path that differs
    private static void Run(Launch launch, int[] observed, int[] data)
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        var expected = Describe(observed, [1, 2, 3, 4], data);
        var failures = new List<string>();
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var bags = Enumerable.Range(0, 4).Select(static i => new HeldRefBag { Data = [i], Tag = i + 1 }).ToArray();
            var seen = new int[observed.Length];
            path.Run(() => launch(bags, seen));
            var actual = Describe(seen, bags.Select(static b => b.Tag), bags.Select(static b => b.Data[0]));
            if (actual != expected)
            {
                failures.Add($"{path.Name}: {actual}, expected {expected}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static string Describe(IEnumerable<int> observed, IEnumerable<int> tags, IEnumerable<int> data) =>
        $"observed=[{string.Join(",", observed)}] tags=[{string.Join(",", tags)}] data=[{string.Join(",", data)}]";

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
