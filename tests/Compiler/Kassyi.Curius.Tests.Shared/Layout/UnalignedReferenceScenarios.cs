using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// Runs the scenarios of <see cref="UnalignedReferenceKernels"/> on one path and compares every byte that they write with
/// what the same C# method writes when .NET runs it.
/// </summary>
public static class UnalignedReferenceScenarios
{
    private const int Count = 4;

    public static IEnumerable<object[]> Numbers() =>
        Enumerable.Range(0, UnalignedReferenceKernels.ScenarioCount).Select(static i => new object[] { i });

    public static void Run(int scenario, Action<Action> run)
    {
        var expected = NewItems();
        var expectedResult = NewResult();
        for (var t = 0; t < Count; t++)
        {
            UnalignedReferenceKernels.Run(scenario, expected, expectedResult, t);
        }

        var actual = NewItems();
        var actualResult = NewResult();
        run(() => UnalignedReferenceKernels.LaunchScenarioKernel(scenario, actual, actualResult, blockDimX: Count));

        Assert.Equal(expectedResult, actualResult);
        Assert.Equal(ToBytes(expected), ToBytes(actual));
        Assert.False(ToBytes(NewItems()).SequenceEqual(ToBytes(actual)) && NewResult().SequenceEqual(actualResult),
            "The scenario wrote nothing.");
    }

    public static void RunKernelBody(Action<Action> run)
    {
        var items = NewItems();
        var result = NewResult();

        run(() => UnalignedReferenceKernels.LaunchKernelBodyKernel(items, result, blockDimX: Count));

        // Value was 10 * (i + 1), Inner.Value 20 + i and Inner.Low i
        Assert.Equal([231, 332, 433, 130, 21, 23, 25, 27], result);
        Assert.Equal([42, 62, 82, 102], items.Select(static item => item.Value));
        Assert.Equal([21, 22, 23, 24], items.Select(static item => item.Inner.Value));
    }

    /// <summary>Nullable fields, and a struct whose copies would not fit the default stack of a CUDA thread.</summary>
    public static void RunExtra(Action<Action> run)
    {
        var expectedItems = NewExtras();
        var expected = NewResult();
        for (var i = 0; i < Count; i++)
        {
            expected[i] = UnalignedReferenceKernels.UseNullable(ref expectedItems[i], 2);
            expected[Count + i] = UnalignedReferenceKernels.UseLarge(ref expectedItems[i].Large, 3);
        }

        var items = NewExtras();
        var result = NewResult();

        run(() => UnalignedReferenceKernels.LaunchExtraKernel(items, result, blockDimX: Count));

        Assert.Equal(expected, result);
        Assert.Equal(expectedItems.Select(static item => (item.Maybe, item.Large.Wide, item.Large.Value, item.Large.Cells[3])),
            items.Select(static item => (item.Maybe, item.Large.Wide, item.Large.Value, item.Large.Cells[3])));
    }

    private static RefExtra[] NewExtras()
    {
        var items = new RefExtra[Count];
        for (var i = 0; i < Count; i++)
        {
            items[i].Maybe = i % 2 == 0 ? null : i + 3;
            items[i].MaybeInner = i < 2 ? null : new RefInner { Low = 1, Value = i };
            items[i].Large.Cells[3] = i;
        }

        return items;
    }

    public static void RunOperatorMacro(Action<Action> run)
    {
        var numbers = new RefNumbers[Count];
        for (var i = 0; i < Count; i++)
        {
            numbers[i].Left.Value = 10 * i;
            numbers[i].Right.Value = 3 + i;
        }

        var result = new int[Count];

        run(() => UnalignedReferenceKernels.LaunchOperatorMacroKernel(numbers, result, blockDimX: Count));

        // The left operand + 2 + the right one
        Assert.Equal([5, 16, 27, 38], numbers.Select(static item => item.Sum.Value));
        Assert.Equal([7, 28, 49, 70], result);
    }

    private static byte[] ToBytes(RefPacked[] items) => MemoryMarshal.AsBytes(items.AsSpan()).ToArray();

    private static int[] NewResult() => Enumerable.Range(1, 2 * Count).ToArray();

    private static unsafe RefPacked[] NewItems()
    {
        var items = new RefPacked[Count];
        for (var i = 0; i < Count; i++)
        {
            ref var item = ref items[i];
            item.Tag = 255;
            item.Value = 10 * (i + 1);
            item.Inner.Low = (byte)i;
            item.Inner.Value = 20 + i;
            item.Wide = i + 0.25;
            item.Flag.Ready = 60 + i;
            item.Short = (short)(-i - 1);
            item.Long = 1_000_000_007L * (i + 1);
            item.Access.Kept = 9 + i;
            item.Access.Wide = 5 + i;
            item.Access.Value = 3 * i + 2;
            item.Access.Flag.Ready = 80 + i;
            for (var k = 0; k < 3; k++)
            {
                item.Cells[k] = 100 * i + k;
                item.Buffer[k] = 1000 * i + k;
                item.Access.Cells[k] = i + k + 1;
            }
        }

        return items;
    }
}
