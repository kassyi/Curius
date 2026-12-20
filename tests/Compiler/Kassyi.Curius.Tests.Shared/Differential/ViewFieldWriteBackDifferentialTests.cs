#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A write through a <c>Memory</c> or <c>ArraySegment</c> field of a <c>ref</c> struct reaches the caller's memory on
/// every path, also when the kernel then clears the struct or its <c>Nullable</c> (which clears the address the view
/// had), and a view field the kernel assigns holds what the kernel assigned or is reported. The oracle is C# itself:
/// the expected values are those a C# call of the kernel's body gives.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ViewFieldWriteBackDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_NullableKeptAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            ViewWriteBag? bag = new ViewWriteBag { Keep = [1], Items = leaves };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchKeepNullableBagKernel(ref bag, blockDimX: 1));
            Assert.Equal(5, leaves[0].Tag);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_NullableSetToNullAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            ViewWriteBag? bag = new ViewWriteBag { Keep = [1], Items = leaves };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchClearNullableBagKernel(ref bag, blockDimX: 1));
            Assert.Equal(5, leaves[0].Tag);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_NullableSetToNullAfterTheWrite_NullableIsNull()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            ViewWriteBag? bag = new ViewWriteBag { Keep = [1], Items = leaves };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchClearNullableBagKernel(ref bag, blockDimX: 1));
            Assert.False(bag.HasValue);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_StructSetToDefaultAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            var bag = new ViewWriteBag { Keep = [1], Items = leaves };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchDefaultBagKernel(ref bag, blockDimX: 1));
            Assert.Equal(5, leaves[0].Tag);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_BlittableElementsNullableSetToNull_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            ViewWriteIntBag? bag = new ViewWriteIntBag { Items = items };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchClearNullableIntBagKernel(ref bag, blockDimX: 1));
            Assert.Equal([5, 2], items);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughSegmentField_NullableSetToNullAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2, 3];
            ViewWriteSegmentBag? bag = new ViewWriteSegmentBag { Items = new ArraySegment<int>(items, 1, 2) };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchClearNullableSegmentBagKernel(ref bag,
                blockDimX: 1));
            Assert.Equal([1, 5, 3], items);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReassignMemoryField_ToDefault_CallerHoldsDefault()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            var bag = new ViewWriteBag { Keep = [1], Items = leaves };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchDefaultViewFieldKernel(ref bag, blockDimX: 1));
            Assert.True(bag.Items.IsEmpty, $"{path.Name}: bag.Items has {bag.Items.Length} elements");
        }
    }

    // The device cannot create memory for the caller, so only default can be given back; the managed path runs the C#
    // itself and hands the other view over, which is the C# result
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignMemoryField_ToAnotherArray_ThrowsInvalidOperation()
    {
        foreach (var path in Paths().Where(static p => p.Path != DiffPath.Managed))
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            var bag = new ViewWriteBag { Keep = [1], Items = leaves };
            var other = new ViewWriteBag { Keep = [2], Items = new ViewWriteLeaf[] { new() { Small = 2, Tag = 2 } } };
            var error = Record.Exception(() => path.Run(() =>
                ViewFieldWriteBackDifferentialKernels.LaunchReassignViewFieldKernel(ref bag, other, blockDimX: 1)));
            Assert.IsType<InvalidOperationException>(error);
        }
    }
}
