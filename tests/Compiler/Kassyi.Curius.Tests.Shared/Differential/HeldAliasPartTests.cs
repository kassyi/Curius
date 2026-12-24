#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;
using K = Kassyi.Curius.Tests.Shared.Differential.HeldAliasPartKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Launches in which arguments of different element types are one memory: a field or an inner struct of an element beside
/// the struct that holds its array, and views that start inside an element of each other. In C# they are the same
/// variables, so a write through one is read through the others and reaches the caller.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.Boundary)]
public sealed class HeldAliasPartTests
{
    private static readonly int[] _data = [0, 1, 2, 3];

    // Views neighbors in an array of references as pairs, as no array of pairs can hold two views one reference apart
    private sealed class PairManager(int[][] slots, int start, bool canPin) : MemoryManager<ShiftedPair>
    {
        public override Span<ShiftedPair> GetSpan() =>
            MemoryMarshal.CreateSpan(ref Unsafe.As<int[], ShiftedPair>(ref slots[start]), 1);

        public override unsafe MemoryHandle Pin(int elementIndex = 0) =>
            canPin
                ? new MemoryHandle(Unsafe.AsPointer(ref GetSpan()[elementIndex]), default, this)
                : throw new NotSupportedException("this memory cannot be pinned");

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }

    // Serves only the thread that made it, as an owner with a buffer per thread or with a lock that this thread holds does
    private sealed class UnpinnableManager(int[] values) : MemoryManager<int>
    {
        private readonly int _owner = Environment.CurrentManagedThreadId;

        public override Span<int> GetSpan() =>
            Environment.CurrentManagedThreadId == _owner
                ? values
                : throw new InvalidOperationException("another thread than the launching one took the span");

        public override MemoryHandle Pin(int elementIndex = 0) =>
            throw new NotSupportedException("this memory cannot be pinned");

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }

    // Counts the pins that a launch has not let go; its owner may refuse every Unpin after the first
    private sealed class CountingManager(int[] pinnedValues, bool throwsAgain) : MemoryManager<int>
    {
        private bool _wasUnpinned;

        public int Pins { get; private set; }

        public override Span<int> GetSpan() => pinnedValues;

        public override unsafe MemoryHandle Pin(int elementIndex = 0)
        {
            Pins++;
            return new MemoryHandle(Unsafe.AsPointer(ref pinnedValues[elementIndex]), default, this);
        }

        public override void Unpin()
        {
            Pins--;
            if (_wasUnpinned && throwsAgain)
            {
                throw new InvalidOperationException("the owner cannot let the memory go");
            }

            _wasUnpinned = true;
        }

        protected override void Dispose(bool disposing)
        {
        }
    }

    private delegate void PairLaunch(ShiftedPairViews views, int[] observed);

    private delegate void ValueViewLaunch(Memory<int> first, Memory<int> second, int[] observed);

    private delegate void OuterLaunch(HeldOuterBag[] outers, int[] observed);

    // Runs the launch over three arrays 1, 2, 3 in a row; First starts at the first and Second at the second. An array
    // that the garbage collector may move is only reached through managers that cannot pin it
    private static void RunPairs(PairLaunch launch, bool canPin, int observed, string after) =>
        HeldAliasRunner.Run(after, [observed], seen =>
        {
            var slots = canPin ? GC.AllocateArray<int[]>(3, pinned: true) : new int[3][];
            for (var i = 0; i < slots.Length; i++)
            {
                slots[i] = [i + 1];
            }

            launch(new ShiftedPairViews
            {
                First = new PairManager(slots, 0, canPin).Memory,
                Second = new PairManager(slots, 1, canPin).Memory
            }, seen);
            return HeldAliasRunner.Join(slots.Select(static s => s[0]));
        });

    // Runs the launch over the values 1, 2, 3, 4 and the same values from the second on, whose owner cannot pin them
    private static void RunUnpinnable(ValueViewLaunch launch) =>
        HeldAliasRunner.Run("1,12,103,4", [12, 103], seen =>
        {
            int[] values = [1, 2, 3, 4];
            var memory = new UnpinnableManager(values).Memory;
            launch(memory, memory[1..], seen);
            return HeldAliasRunner.Join(values);
        });

    // Runs the launch over two outer elements: ids 1, 2, tags 3, 4, data 5, 6
    private static void RunOuters(OuterLaunch launch, int[] observed, string after) =>
        HeldAliasRunner.Run(after, observed, seen =>
        {
            HeldOuterBag[] outers =
            [
                new() { Id = 1, Inner = new HeldRefBag { Data = [5], Tag = 3 } },
                new() { Id = 2, Inner = new HeldRefBag { Data = [6], Tag = 4 } }
            ];
            launch(outers, seen);
            return $"{HeldAliasRunner.Join(outers.Select(static o => o.Id))}|" +
                $"{HeldAliasRunner.Join(outers.Select(static o => o.Inner.Tag))}|" +
                HeldAliasRunner.Join(outers.Select(static o => o.Inner.Data[0]));
        });

    [SkippableFact]
    public void Read_InTagOfHeldElement_CallerValues() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
            K.LaunchInTagReadKernel(new HeldRefBagHolder { Bags = bags }, in bags[0].Tag, seen, blockDimX: 1),
            [3], [1, 2, 3, 4], _data);

    [SkippableTheory]
    [InlineData(0, new[] { 11, 2 }, new[] { 11, 2, 3, 4 })]
    [InlineData(1, new[] { 1, 12 }, new[] { 1, 12, 3, 4 })]
    [InlineData(3, new[] { 1, 2 }, new[] { 1, 2, 3, 14 })]
    public void WriteThroughRefTag_HeldElements_OneMemory(int index, int[] observed, int[] tags) =>
        HeldAliasRunner.RunBags((bags, seen) =>
            K.LaunchRefTagWriteKernel(new HeldRefBagHolder { Bags = bags }, ref bags[index].Tag, seen, blockDimX: 1),
            observed, tags, _data);

    [SkippableFact]
    public void WriteThroughHeldElement_InTag_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
            K.LaunchHeldWriteInTagKernel(new HeldRefBagHolder { Bags = bags }, in bags[0].Tag, seen, blockDimX: 1),
            [11], [11, 2, 3, 4], _data);

    [SkippableFact]
    public void WriteThroughHeldElement_RefTag_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
            K.LaunchHeldWriteRefTagKernel(new HeldRefBagHolder { Bags = bags }, ref bags[0].Tag, seen, blockDimX: 1),
            [11, 111], [111, 2, 3, 4], _data);

    [SkippableFact]
    public void WriteThroughRefTag_ArraysOfTheHeldElements_ReachTheCaller() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
        {
            K.LaunchRefTagAndHeldDataKernel(new HeldRefBagHolder { Bags = bags }, ref bags[0].Tag, seen, blockDimX: 1);
            Assert.Same(bags[3].Data, bags[2].Data);
        }, [11, 3], [11, 2, 3, 4], [0, 101, 3, 3]);

    [SkippableFact]
    public void WriteThroughRefTag_InElementAndHolder_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchInBagAndRefTagKernel(
            new HeldRefBagHolder { Bags = bags }, in bags[0], ref bags[0].Tag, seen, blockDimX: 1),
            [11, 11, 100], [11, 2, 3, 4], [100, 1, 2, 3]);

    [SkippableFact]
    public void WriteThroughRefElement_InTagAndHolder_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchRefBagAndInTagKernel(
            new HeldRefBagHolder { Bags = bags }, ref bags[1], in bags[1].Tag, seen, blockDimX: 1),
            [12, 112, 112], [1, 112, 3, 4], _data);

    // The span starts one element after the array, so no two of the three arguments cover the same bytes
    [SkippableFact]
    public void WriteThroughThreeArguments_SliceTagAndHolder_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchSpanRefTagAndHolderKernel(
            new HeldRefBagHolder { Bags = bags }, bags.AsSpan(1, 2), ref bags[1].Tag, seen, blockDimX: 1),
            [12, 112, 1112], [1, 1112, 3, 4], _data);

    [SkippableFact]
    public void WriteThroughRefTag_SpanOfElements_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
            K.LaunchSpanAndRefTagKernel(bags, ref bags[1].Tag, seen, blockDimX: 1),
            [12, 112], [1, 112, 3, 4], _data);

    [SkippableFact]
    public void WriteThroughTwoRefTags_HeldElements_OneMemory() =>
        HeldAliasRunner.RunBags(static (bags, seen) => K.LaunchTwoRefTagsKernel(
            new HeldRefBagHolder { Bags = bags }, ref bags[0].Tag, ref bags[2].Tag, seen, blockDimX: 1),
            [11, 103, 2], [11, 2, 103, 4], _data);

    [SkippableFact]
    public void WriteThroughRefInnerStruct_HeldOuterElements_OneMemory() =>
        RunOuters(static (outers, seen) => K.LaunchRefInnerKernel(
            new HeldOuterBagHolder { Outers = outers }, ref outers[1].Inner, seen, blockDimX: 1),
            [14, 106, 114], "1,1002|3,114|5,106");

    [SkippableFact]
    public void WriteThroughHeldOuterElements_InInnerStruct_OneMemory() =>
        RunOuters(static (outers, seen) => K.LaunchInInnerKernel(
            new HeldOuterBagHolder { Outers = outers }, in outers[1].Inner, seen, blockDimX: 1),
            [14, 106], "1,2|3,14|5,106");

    [SkippableFact]
    public void WriteThroughThreeDepths_OuterInnerAndTag_OneMemory() =>
        RunOuters(static (outers, seen) => K.LaunchOuterInnerAndTagKernel(
            ref outers[0], ref outers[0].Inner, ref outers[0].Inner.Tag, seen, blockDimX: 1),
            [13, 113, 1113], "1,2|1113,4|5,6");

    // The kernel works on a copy of [In] elements: the in argument reads its writes, the caller does not
    [SkippableFact]
    public void WriteThroughInElements_InTag_OneCopyTheCallerDoesNotSee() =>
        HeldAliasRunner.RunBags(static (bags, seen) =>
            K.LaunchInBagsAndInTagKernel(bags, in bags[0].Tag, seen, blockDimX: 1),
            [11, 100], [1, 2, 3, 4], _data);

    // The array that an in struct holds is the caller's, also when the struct is a part of an [In] element
    [SkippableFact]
    public void WriteThroughInElements_InInnerStruct_OnlyItsArrayReachesTheCaller() =>
        RunOuters(static (outers, seen) =>
            K.LaunchInOutersAndInInnerKernel(outers, in outers[1].Inner, seen, blockDimX: 1),
            [14, 106], "1,2|3,4|5,106");

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_ViewsOneReferenceApart_CallerValues(bool canPin) =>
        RunPairs(static (views, seen) => K.LaunchPairReadKernel(views, seen, blockDimX: 1), canPin, 4, "1,2,3");

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void WriteIntoArray_ViewsOneReferenceApart_OneMemory(bool canPin) =>
        RunPairs(static (views, seen) => K.LaunchPairWriteInnerKernel(views, seen, blockDimX: 1), canPin, 12, "1,12,3");

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AssignOtherReference_ViewsOneReferenceApart_OneMemory(bool canPin) =>
        RunPairs(static (views, seen) => K.LaunchPairWriteOtherKernel(views, seen, blockDimX: 1), canPin, 2, "2,2,3");

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AssignSharedReference_ViewsOneReferenceApart_OneMemory(bool canPin) =>
        RunPairs(static (views, seen) => K.LaunchPairWriteSameKernel(views, seen, blockDimX: 1), canPin, 1, "1,1,3");

    [SkippableFact]
    public void WriteThroughViews_ManagerThatCannotPin_OneMemory() =>
        RunUnpinnable(static (first, second, seen) =>
            K.LaunchValueViewsKernel(new HeldValueViews { First = first, Second = second }, seen, blockDimX: 1));

    // The native launch pins each view twice: to compare the arguments, and for the kernel
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_SecondUnpinOfTheFirstArgumentThrows_LetsTheSecondArgumentGo()
    {
        // One entry per path, in the order of DiffPaths.Available
        var threw = new List<bool>();
        HeldAliasRunner.Run("0,0", [3], seen =>
        {
            var pinned = GC.AllocateArray<int>(2, pinned: true);
            (pinned[0], pinned[1]) = (1, 2);
            var first = new CountingManager(pinned, throwsAgain: true);
            var second = new CountingManager(pinned, throwsAgain: false);
            var error = Record.Exception(() => K.LaunchTwoViewHoldersKernel(
                new HeldValueViews { First = first.Memory[..1] }, new HeldValueViews { First = second.Memory[1..] }, seen,
                blockDimX: 1));
            Assert.True(error is null or InvalidOperationException, error?.ToString());
            threw.Add(error is not null);
            return HeldAliasRunner.Join([first.Pins, second.Pins]);
        });

        // Without the exception the launch would let the second argument go anyway, and the test would check nothing
        for (var i = 0; i < threw.Count; i++)
        {
            if (DiffPaths.Available[i].Path == DiffPath.Native)
            {
                Assert.True(threw[i], "the native launch did not unpin the first view twice");
            }
        }
    }

    [SkippableFact]
    public void WriteThroughInnerViews_ManagerThatCannotPin_OneMemory() =>
        RunUnpinnable(static (first, second, seen) =>
            K.LaunchInnerValueViewsKernel(
                new HeldInnerValueViews { Inner = new HeldValueViews { First = first, Second = second } }, seen,
                blockDimX: 1));

    [SkippableFact]
    public void WriteThroughOptionalViews_ManagerThatCannotPin_OneMemory() =>
        RunUnpinnable(static (first, second, seen) =>
            K.LaunchOptionalValueViewsKernel(new HeldOptionalValueViews { First = first, Second = second }, seen,
                blockDimX: 1));

    [SkippableFact]
    public void WriteThroughViewRows_ManagerThatCannotPin_OneMemory() =>
        RunUnpinnable(static (first, second, seen) =>
            K.LaunchValueViewRowsKernel(new HeldValueViewRows { Rows = [first, second] }, seen, blockDimX: 1));

    [SkippableFact]
    public void WriteThroughViewArguments_ManagerThatCannotPin_OneMemory() =>
        RunUnpinnable(static (first, second, seen) =>
            K.LaunchValueViewArgumentsKernel(first, second, seen, blockDimX: 1));

    [SkippableFact]
    public void WriteThroughFirstHolder_SecondFieldOfTheSameStructTypeHoldsTheArray_OneMemory() =>
        HeldAliasRunner.Run("1,2,3,14", [14], static seen =>
        {
            HeldAutoPair[] pairs = [new() { First = 1, Second = 2 }, new() { First = 3, Second = 4 }];
            var holder = new HeldAutoPairHolder { Pairs = pairs };
            K.LaunchHolderPairOfArraysKernel(new HeldAutoPairHolderPair { First = holder, Second = holder }, seen,
                blockDimX: 1);
            return HeldAliasRunner.Join(MemoryMarshal.Cast<HeldAutoPair, int>(pairs).ToArray());
        });

    [SkippableFact]
    public void WriteThroughHeldValues_SpanOfConvertedElementsOverTheirStart_OneMemory() =>
        HeldAliasRunner.Run("1001,12,3,4,105", [5, 12, 1001], static seen =>
        {
            int[] items = [1, 2, 3, 4, 5];
            K.LaunchHeldValuesAndPairsKernel(new HeldValues { Items = items },
                MemoryMarshal.Cast<int, HeldAutoPair>(items.AsSpan(0, 4)), seen, blockDimX: 1);
            return HeldAliasRunner.Join(items);
        });
}
