#nullable enable
using System;
using System.Buffers;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

    // The paths whose launcher takes the view back from the device; the managed path runs the kernel's C# itself, which
    // hands the assigned view over
    private static DiffPathRunner[] DevicePaths()
    {
        var paths = DiffPaths.Available.Where(static p => p.Path != DiffPath.Managed).ToArray();
        Skip.If(paths.Length == 0, "No native or CUDA path in this build");
        return paths;
    }

    private static string Describe(Memory<int> view) =>
        view.Equals(default(Memory<int>)) ? "default" : $"[{string.Join(",", view.ToArray())}]";

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReassignNullableMemoryField_ToDefaultValue_CallerHoldsAnEmptyValue()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            var bag = new ViewWriteOptBag { Items = items.AsMemory() };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchOptDefaultValueKernel(ref bag, blockDimX: 1));
            Assert.Equal("has=True view=default", $"has={bag.Items.HasValue} view={Describe(bag.Items.GetValueOrDefault())}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReassignNullableMemoryField_ToNull_CallerHoldsNull()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            var bag = new ViewWriteOptBag { Items = items.AsMemory() };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchOptNullKernel(ref bag, blockDimX: 1));
            Assert.False(bag.Items.HasValue);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignNullableMemoryField_ToASlice_ThrowsInvalidOperation()
    {
        foreach (var path in DevicePaths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            var bag = new ViewWriteOptBag { Items = items.AsMemory() };
            var error = Record.Exception(() => path.Run(() =>
                ViewFieldWriteBackDifferentialKernels.LaunchOptSliceKernel(ref bag, blockDimX: 1)));
            Assert.IsType<InvalidOperationException>(error);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_ElementOfAnArraySetToDefaultAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            ViewWriteIntBag[] bags = [new() { Items = items }];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchArrayElementClearKernel(bags, blockDimX: 1));
            Assert.Equal([5, 2], items);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_ElementOfAnArraySetToDefaultAfterTheWrite_ElementIsDefault()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            ViewWriteIntBag[] bags = [new() { Items = items }];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchArrayElementClearKernel(bags, blockDimX: 1));
            Assert.Equal("default", Describe(bags[0].Items));
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_ConvertedElementOfAnArraySetToDefault_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            ViewWriteLeafBag[] bags = [new() { Items = leaves }];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchArrayElementLeafClearKernel(bags, blockDimX: 1));
            Assert.Equal(5, leaves[0].Tag);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_ConvertedElementOfAnArraySetToDefault_ElementIsDefault()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            ViewWriteLeafBag[] bags = [new() { Items = leaves }];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchArrayElementLeafClearKernel(bags, blockDimX: 1));
            Assert.Equal(0, bags[0].Items.Length);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_ElementOfASpanSetToDefaultAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            ViewWriteIntBag[] bags = [new() { Items = items }];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchSpanElementClearKernel(bags.AsSpan(),
                blockDimX: 1));
            Assert.Equal([5, 2], items);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_ElementOfAMemorySetToDefaultAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            ViewWriteIntBag[] bags = [new() { Items = items }];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchMemoryElementClearKernel(bags.AsMemory(),
                blockDimX: 1));
            Assert.Equal([5, 2], items);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReassignMemoryField_ElementOfAnArrayGetsDefault_ElementHoldsDefault()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            ViewWriteIntBag[] bags = [new() { Items = items }];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchArrayElementDefaultFieldKernel(bags,
                blockDimX: 1));
            Assert.Equal("default", Describe(bags[0].Items));
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignMemoryField_ElementOfAnArrayGetsASlice_ThrowsInvalidOperation()
    {
        foreach (var path in DevicePaths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            ViewWriteIntBag[] bags = [new() { Items = items }];
            var error = Record.Exception(() => path.Run(() =>
                ViewFieldWriteBackDifferentialKernels.LaunchArrayElementSliceKernel(bags, blockDimX: 1)));
            Assert.IsType<InvalidOperationException>(error);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignMemoryField_ConvertedElementOfAnArrayGetsASlice_ThrowsInvalidOperation()
    {
        foreach (var path in DevicePaths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }, new() { Small = 2, Tag = 2 }];
            ViewWriteLeafBag[] bags = [new() { Items = leaves }];
            var error = Record.Exception(() => path.Run(() =>
                ViewFieldWriteBackDifferentialKernels.LaunchArrayElementLeafSliceKernel(bags, blockDimX: 1)));
            Assert.IsType<InvalidOperationException>(error);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReassignSegmentField_ToDefault_CallerHoldsNoArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2, 3];
            var bag = new ViewWriteSegmentBag { Items = new ArraySegment<int>(items, 1, 2) };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchSegmentDefaultKernel(ref bag, blockDimX: 1));
            Assert.Null(bag.Items.Array);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SetStructToDefault_OutStruct_CallerHoldsDefaultView()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2];
            var bag = new ViewWriteIntBag { Items = items };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchOutDefaultKernel(out bag, blockDimX: 1));
            Assert.Equal("default", Describe(bag.Items));
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThroughMemoryField_NestedStructSetToDefaultAfterTheWrite_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            var outer = new ViewWriteOuter { Tag = 3, Inner = new ViewWriteLeafBag { Items = leaves } };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchNestedClearKernel(ref outer, blockDimX: 1));
            Assert.Equal(5, leaves[0].Tag);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignMemoryField_NestedFieldGetsASlice_ThrowsInvalidOperation()
    {
        foreach (var path in DevicePaths())
        {
            path.Preflight?.Invoke();
            ViewWriteLeaf[] leaves = [new() { Small = 1, Tag = 1 }, new() { Small = 2, Tag = 2 }];
            var outer = new ViewWriteOuter { Tag = 3, Inner = new ViewWriteLeafBag { Items = leaves } };
            var error = Record.Exception(() => path.Run(() =>
                ViewFieldWriteBackDifferentialKernels.LaunchNestedSliceKernel(ref outer, blockDimX: 1)));
            Assert.IsType<InvalidOperationException>(error);
        }
    }

    public static TheoryData<string> ViewKinds() =>
        new() { "default", "emptyArray", "emptyAtOffset", "slice", "manager", "managerEmpty" };

    private static Memory<int> MakeView(string kind, int[] backing) => kind switch
    {
        "default" => default,
        "emptyArray" => new int[0],
        "emptyAtOffset" => backing.AsMemory(2, 0),
        "slice" => backing.AsMemory(1, 2),
        "manager" => new BackingMemoryManager(backing).Memory,
        "managerEmpty" => new BackingMemoryManager(backing).Memory.Slice(1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // A kernel that clears the struct gives the caller a default view, whatever the view's form: an empty view over an
    // array has an address on the device as well, which the launcher must record to see the clear
    // mutant: CUDA records the view only when it is not empty -> emptyArray, emptyAtOffset and managerEmpty keep the view
    [SkippableTheory]
    [MemberData(nameof(ViewKinds))]
    [Scenario(TestScenario.Boundary)]
    public void SetStructToDefault_AnyViewForm_CallerHoldsDefaultView(string kind)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] backing = [1, 2, 3];
            var bag = new ViewWriteIntBag { Items = MakeView(kind, backing) };
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchClearIntBagKernel(ref bag, blockDimX: 1));
            Assert.True(bag.Items.Equals(default(Memory<int>)), $"{path.Name}: the view is {Describe(bag.Items)}");
        }
    }

    // A default view has no address to compare with: any address the kernel left in it is an assignment, here of an
    // empty view that is not default (the device cannot give the caller the array behind it)
    // mutant: the assignment check drops (IsNull(view) && native.Data != 0) -> CUDA keeps default without a report
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignMemoryField_DefaultGetsAnEmptyView_ThrowsInvalidOperation()
    {
        foreach (var path in DevicePaths())
        {
            path.Preflight?.Invoke();
            var bag = new ViewWriteIntBag();
            int[] other = [7];
            var error = Record.Exception(() => path.Run(() =>
                ViewFieldWriteBackDifferentialKernels.LaunchAssignEmptyViewKernel(ref bag, other, blockDimX: 1)));
            Assert.IsType<InvalidOperationException>(error);
        }
    }

    // A kernel that never assigns the view must not be reported, whatever the view's form: no address to compare for
    // default, an address for an empty one, a MemoryManager behind the view
    [SkippableTheory]
    [MemberData(nameof(ViewKinds))]
    [Scenario(TestScenario.Boundary)]
    public void ReadMemoryLength_ViewNeverAssigned_NoThrow(string kind)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] backing = [1, 2, 3];
            var view = MakeView(kind, backing);
            var bag = new ViewWriteIntBag { Items = view };
            int[] sink = [-1];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchUntouchedKernel(ref bag, sink, blockDimX: 1));
            Assert.Equal(view.Length, sink[0]);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(ViewKinds))]
    [Scenario(TestScenario.Boundary)]
    public void ReadMemoryLength_ViewNeverAssigned_ViewUnchanged(string kind)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] backing = [1, 2, 3];
            var view = MakeView(kind, backing);
            var bag = new ViewWriteIntBag { Items = view };
            int[] sink = [-1];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchUntouchedKernel(ref bag, sink, blockDimX: 1));
            Assert.True(bag.Items.Equals(view), $"{path.Name}: the view changed to {Describe(bag.Items)}");
        }
    }

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [Scenario(TestScenario.Boundary)]
    public void ReadMemoryLength_ConvertedElementsNeverAssigned_NoThrow(int length)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bag = new ViewWriteLeafBag { Items = new ViewWriteLeaf[length] };
            int[] sink = [-1];
            path.Run(() => ViewFieldWriteBackDifferentialKernels.LaunchUntouchedLeafKernel(ref bag, sink,
                blockDimX: 1));
            Assert.Equal(length, sink[0]);
        }
    }

    // A memory manager over an array, whose memory the launchers pin through the manager
    private sealed class BackingMemoryManager(int[] backing) : MemoryManager<int>
    {
        public override Span<int> GetSpan() => backing;

        public override unsafe MemoryHandle Pin(int elementIndex = 0)
        {
            var handle = GCHandle.Alloc(backing, GCHandleType.Pinned);
            return new MemoryHandle(Unsafe.AsPointer(ref backing[elementIndex]), handle, this);
        }

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }
}
