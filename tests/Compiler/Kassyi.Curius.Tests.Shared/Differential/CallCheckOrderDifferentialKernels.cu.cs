#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct whose members take arguments that check.</summary>
public partial struct CallCheckOrderBox
{
    public int V;

    public CallCheckOrderBox(int x, int y) => V = x * 10 + y;

    [GpuDeviceFunction]
    public readonly int Plus(int x, int y) => V * 100 + x * 10 + y;

    public readonly int this[int x, int y] => V * 100 + x * 10 + y;

    public readonly int this[int x] => V * 10 + x;
}

/// <summary>A struct whose indexer has a setter that takes arguments that check.</summary>
public partial struct CallCheckOrderSlots
{
    public int V;

    public int this[int x, int y]
    {
        readonly get => V;
        set => V = x * 100 + y * 10 + value;
    }
}

/// <summary>A struct whose operators are macros, with operands that check.</summary>
public partial struct CallCheckOrderNumber
{
    public int V;

    [GpuOperatorMacro(typeof(CallCheckOrderNumber), nameof(Join))]
    public static CallCheckOrderNumber operator +(CallCheckOrderNumber x, CallCheckOrderNumber y) =>
        new() { V = x.V * 100 + y.V };

    [GpuDeviceFunction]
    public static void Join(ref CallCheckOrderNumber result, CallCheckOrderNumber x, CallCheckOrderNumber y) =>
        result.V = x.V * 100 + y.V;

    [GpuOperatorMacro(typeof(CallCheckOrderNumber), nameof(JoinValue))]
    public static CallCheckOrderNumber operator +(CallCheckOrderNumber x, int y) => new() { V = x.V * 100 + y };

    [GpuDeviceFunction]
    public static void JoinValue(ref CallCheckOrderNumber result, CallCheckOrderNumber x, int y) =>
        result.V = x.V * 100 + y;
}

/// <summary>
/// Kernels whose calls take several operands that each run a check, or a check beside an argument that the call checks
/// for null (#2783 (when two call arguments each check, the native CPU path can throw the later argument's exception
/// first)): C# evaluates the operands from left to right, so the exception of the earlier one is thrown, and passes an
/// array without a check. <c>a[0]</c> throws <see cref="NullReferenceException"/> for a null array and <c>100 / y</c>
/// throws <see cref="DivideByZeroException"/> for 0. Each kernel runs on one thread.
/// </summary>
#pragma warning disable CS8602, CS8604 // C#: NullReferenceException on a null array, which the tests check
public static partial class CallCheckOrderDifferentialKernels
{
    // --- Two arguments that each run a check ---

    [GpuKernel]
    public static void NullThenDivisionKernel(int[] o, int[]? a, int y) => o[0] = Two(a[0], 100 / y);

    [GpuKernel]
    public static void DivisionThenNullKernel(int[] o, int[]? a, int y) => o[0] = Two(100 / y, a[0]);

    [GpuKernel]
    public static void CallThenCallKernel(int[] o, int[]? a, int y) => o[0] = Two(First(a), Quotient(y));

    // The two that check are not next to each other
    [GpuKernel]
    public static void ApartKernel(int[] o, int[]? a, int y) => o[0] = Three(100 / y, y, a[0]);

    [GpuKernel]
    public static void NamedOutOfOrderKernel(int[] o, int[]? a, int y) => o[0] = Two(y: 100 / y, x: a[0]);

    [GpuKernel]
    public static void NestedKernel(int[] o, int[]? a, int y) => o[0] = Two(Two(y, a[0]), Two(100 / y, y));

    // More operands than one __curius_args holds, the first and the last of which check
    [GpuKernel]
    public static void NineKernel(int[] o, int[]? a, int y) =>
        o[0] = Nine(100 / y, y, y + 1, y + 2, y + 3, y + 4, y + 5, y + 6, a[0]);

    // An element passed by reference is checked when it is named
    [GpuKernel]
    public static void InElementKernel(int[] o, int[]? a, int y) => o[0] = TwoIn(100 / y, in a[0]);

    [GpuKernel]
    public static void RefElementKernel(int[] o, int[]? a, int y)
    {
        o[0] = AddRef(ref a[0], 100 / y);
    }

    // --- A check beside an argument that the call checks for null: C# throws in the callee, after every argument ---

    [GpuKernel]
    public static void DivisionThenArrayKernel(int[] o, int[]? a, int y) => o[0] = ValueAndArray(100 / y, a);

    [GpuKernel]
    public static void ArrayThenDivisionKernel(int[] o, int[]? a, int y) => o[0] = ArrayAndValue(a, 100 / y);

    // --- Other calls ---

    [GpuKernel]
    public static void ConstructorKernel(int[] o, int[]? a, int y)
    {
        var box = new CallCheckOrderBox(100 / y, a[0]);
        o[0] = box.V;
    }

    [GpuKernel]
    public static void ReceiverThenArgumentKernel(int[] o, int[]? a, int y) => o[0] = a[0].PlusTen(100 / y);

    [GpuKernel]
    public static void InstanceKernel(int[] o, int[]? a, int y)
    {
        var box = new CallCheckOrderBox { V = 3 };
        o[0] = box.Plus(100 / y, a[0]);
    }

    [GpuKernel]
    public static void IndexerKernel(int[] o, int[]? a, int y)
    {
        var box = new CallCheckOrderBox { V = 3 };
        o[0] = box[100 / y, a[0]];
    }

    // The element that receives the call checks before the arguments
    [GpuKernel]
    public static void IndexerOfElementKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[3];
        boxes[2].V = 3;
        o[0] = boxes[a[0] - 5][100 / y, a[1]];
    }

    [GpuKernel]
    public static void IndexerOfOutsideElementKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[3];
        o[0] = boxes[y][100 / y, a[0]];
    }

    // One argument checks, after the element that receives the call
    [GpuKernel]
    public static void IndexerOfElementOneCheckKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[3];
        boxes[2].V = 3;
        o[0] = boxes[a[0] - 5][100 / y, 1];
    }

    // An argument writes the index of the element that receives the call, which C# has read before
    [GpuKernel]
    public static void IndexerReceiverWrittenKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[2];
        boxes[0].V = 3;
        boxes[1].V = 4;
        var i = 0;
        o[0] = boxes[i][100 / y + i++, a[0]];
    }

    [GpuKernel]
    public static void IndexerReceiverWrittenLastKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[2];
        boxes[0].V = 3;
        boxes[1].V = 4;
        var i = 0;
        o[0] = boxes[i][a[0], 100 / y + i++];
    }

    // The receiver checks as well, and is a value in the second kernel
    [GpuKernel]
    public static void IndexerReceiverWrittenAndCheckedKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[2];
        boxes[0].V = 3;
        boxes[1].V = 4;
        var i = 0;
        o[0] = boxes[a[1] - 1 + i][100 / y + i++, a[0]];
    }

    // One argument, without a check
    [GpuKernel]
    public static void IndexerReceiverWrittenByOneKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[2];
        boxes[0].V = 3;
        boxes[1].V = 4;
        var i = 0;
        o[0] = boxes[i][i++ + y];
    }

    // The receiver and both arguments interfere with each other
    [GpuKernel]
    public static void IndexerAllWriteKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[4];
        for (var k = 0; k < boxes.Length; k++)
        {
            boxes[k].V = k + 3;
        }

        var i = 0;
        o[0] = boxes[i++][i++ + y, i];
    }

    [GpuKernel]
    public static void IndexerOfValueWrittenKernel(int[] o, int[]? a, int y)
    {
        var i = 3;
        o[0] = BoxOf(i)[100 / y + i++, a[0]];
    }

    [GpuKernel]
    public static void InstanceReceiverWrittenKernel(int[] o, int[]? a, int y)
    {
        var boxes = new CallCheckOrderBox[2];
        boxes[0].V = 3;
        boxes[1].V = 4;
        var i = 0;
        o[0] = boxes[i].Plus(100 / y + i++, a[0]);
    }

    [GpuKernel]
    public static void IndexerStoreKernel(int[] o, int[]? a, int y)
    {
        var slots = new CallCheckOrderSlots();
        slots[a[0], 100 / y] = a[1];
        o[0] = slots.V;
    }

    [GpuKernel]
    public static void IndexerStoreValueKernel(int[] o, int[]? a, int y)
    {
        var slots = new CallCheckOrderSlots();
        slots[y, 100 / y] = a[0];
        o[0] = slots.V;
    }

    // --- The operands and the target of an operator macro ---

    [GpuKernel]
    public static void MacroNullThenDivisionKernel(int[] o, int[]? a, int y)
    {
        CallCheckOrderNumber sum = default;
        sum = NumberOf(a) + NumberOf(y);
        o[0] = sum.V;
    }

    [GpuKernel]
    public static void MacroDivisionThenNullKernel(int[] o, int[]? a, int y)
    {
        CallCheckOrderNumber sum = default;
        sum = NumberOf(y) + NumberOf(a);
        o[0] = sum.V;
    }

    [GpuKernel]
    public static void MacroNestedKernel(int[] o, int[]? a, int y)
    {
        CallCheckOrderNumber one = default;
        one.V = 1;
        CallCheckOrderNumber sum = default;
        sum = NumberOf(a) + (one + NumberOf(y));
        o[0] = sum.V;
    }

    // C# evaluates the index of the target before the operands
    [GpuKernel]
    public static void MacroTargetIndexKernel(int[] o, int[]? a, int y)
    {
        var sums = new CallCheckOrderNumber[26];
        sums[100 / y] = NumberOf(a) + NumberOf(a);
        o[0] = sums[25].V;
    }

    // and checks the element when it stores the value, after them
    [GpuKernel]
    public static void MacroOutsideTargetKernel(int[] o, int[]? a, int y)
    {
        var sums = new CallCheckOrderNumber[2];
        sums[y + 2] = NumberOf(a) + NumberOf(y);
        o[0] = sums[0].V;
    }

    // The operand writes o[0] through a reference, without a check of its own, before the element is checked
    [GpuKernel]
    public static void MacroOutsideTargetWriteKernel(int[] o, int[]? a, int y)
    {
        CallCheckOrderNumber one = default;
        one.V = 1;
        var sums = new CallCheckOrderNumber[2];
        ref var first = ref o[0];
        sums[y >> 1] = one + (first = 5);
        o[0] = sums[0].V;
    }

    [GpuKernel]
    public static void MathMaxKernel(int[] o, int[]? a, int y) => o[0] = Math.Max(100 / y, a[0]);

    [GpuKernel]
    public static void DelegateKernel(int[] o, int[]? a, int y)
    {
        Func<int, int, int> two = static (p, q) => p * 10 + q;
        o[0] = two(100 / y, a[0]);
    }

    [GpuKernel]
    public static void SpanSliceKernel(int[] o, int[]? a, int y)
    {
        Span<int> s = stackalloc int[30];
        s[25] = 6;
        o[0] = s.Slice(100 / y, a[1])[0];
    }

    // Array.Fill checks the array after C# has evaluated the value
    [GpuKernel]
    public static void ArrayFillKernel(int[] o, int[]? a, int y)
    {
        Array.Fill(a, 100 / y);
        o[0] = a[1];
    }

    [GpuDeviceFunction]
    private static int Two(int x, int y) => x * 10 + y;

    [GpuDeviceFunction]
    private static int Three(int x, int y, int z) => x * 100 + y * 10 + z;

    [GpuDeviceFunction]
    private static int Nine(int a, int b, int c, int d, int e, int f, int g, int h, int i) =>
        a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9;

    [GpuDeviceFunction]
    private static int TwoIn(int x, in int y) => x * 10 + y;

    [GpuDeviceFunction]
    private static int AddRef(ref int x, int y)
    {
        x += y;
        return x * 10 + y;
    }

    [GpuDeviceFunction]
    private static int ValueAndArray(int x, int[] a) => x * 10 + a[0];

    [GpuDeviceFunction]
    private static int ArrayAndValue(int[] a, int x) => x * 10 + a[0];

    [GpuDeviceFunction]
    private static int PlusTen(this int x, int y) => x * 10 + y;

    [GpuDeviceFunction]
    private static CallCheckOrderNumber NumberOf(int[]? a) => new() { V = a[0] };

    [GpuDeviceFunction]
    private static CallCheckOrderNumber NumberOf(int y) => new() { V = 100 / y };

    [GpuDeviceFunction]
    private static CallCheckOrderBox BoxOf(int v) => new() { V = v };

    [GpuDeviceFunction]
    private static int First(int[]? a) => a[0];

    [GpuDeviceFunction]
    private static int Quotient(int y) => 100 / y;
}
