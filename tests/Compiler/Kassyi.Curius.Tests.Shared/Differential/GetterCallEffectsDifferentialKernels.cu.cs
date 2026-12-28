#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for a getter that runs while a location or an argument is evaluated: a ref-returning getter
/// that finds the target of an assignment runs once and before the right side, and a getter whose value an <c>in</c>
/// parameter takes, of a call or of an operator macro, runs before the later arguments.
/// </summary>
public static partial class GetterCallEffectsDifferentialKernels
{
    // Each target form writes three results: the two elements the getter may select, and how often it ran
    public const int TargetForms = 4;

    public const int ArgumentForms = 4;

    public const int MacroForms = 2;

    public const int Scale = 10000;

    [GpuDeviceFunction]
    public static int ReadFirst(in int a, int b) => (a * Scale) + b;

    [GpuDeviceFunction]
    public static int Peek(in int value) => value;

    [GpuDeviceFunction]
    public static int Bump(ref GetterCounter c)
    {
        c.Value += 1;
        return c.Value;
    }

    [GpuDeviceFunction]
    public static int ReadAfterBarrier(GetterCounter c, int b)
    {
        Gpu.SyncThreads();
        return (c.Value * Scale) + b;
    }

    [GpuDeviceFunction]
    private static void Reset(ref GetterCursor h, int first, int x)
    {
        h.At = first;
        h.Data[first] = x;
        h.Data[first + 1] = x + 100;
    }

    [GpuDeviceFunction]
    private static void Store(int[] r, int at, in GetterCursor h, int first)
    {
        r[at] = h.Data[first];
        r[at + 1] = h.Data[first + 1];
        r[at + 2] = h.At - first;
    }

    [GpuKernel]
    public static void RefGetterTargetKernel(int[] xs, int[] cells, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0x3FF;
        int first = tid * 2;
        int row = tid * TargetForms * 3;
        int other = 0;
        var h = new GetterCursor { Data = cells, At = first };

        Reset(ref h, first, x);
        (x >= 0 ? ref h.Next : ref other) += 7;
        Store(r, row, in h, first);

        Reset(ref h, first, x);
        (x >= 0 ? ref h.Next : ref other)++;
        Store(r, row + 3, in h, first);

        // ! states that the variable is not null; it is written here because the test is about x! being the variable x
        System.Span<GetterCounter> counters = stackalloc GetterCounter[2];
        counters[0].Value = x;
        counters[1].Value = x + 100;
        int k = 0;
        counters[k++]!.Value += 7;
        r[row + 6] = counters[0].Value;
        r[row + 7] = counters[1].Value;
        r[row + 8] = k;

        // The getter moves At before the right side reads it
        Reset(ref h, first, x);
        (x >= 0 ? ref h.Next : ref other) = h.At - first;
        Store(r, row + 9, in h, first);
    }

    [GpuKernel]
    public static void InGetterArgumentKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0x3FF;
        int row = tid * ArgumentForms;

        var c = new GetterCounter { Value = x };
        r[row] = ReadFirst(c.Current, Bump(ref c));

        c = new GetterCounter { Value = x };
        r[row + 1] = ReadFirst(c[0], Bump(ref c));

        c = new GetterCounter { Value = x };
        r[row + 2] = (c.Value * Scale) + Peek(c.Next);

        c = new GetterCounter { Value = x };
        r[row + 3] = ReadAfterBarrier(c, Peek(c.Next));
    }

    // Writes the result, then reads left again, as an operator macro may
    [GpuDeviceFunction]
    public static void AddCells(ref GetterCell result, in GetterCell left, in GetterCell right)
    {
        result.V = left.V + right.V;
        result.V = result.V + left.V * 100;
    }

    [GpuDeviceFunction]
    public static GetterCell TakeCell(ref GetterCellSource source)
    {
        source.Value += 1;
        return new GetterCell(source.Value);
    }

    [GpuKernel]
    public static void MacroGetterOperandKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0x3FF;
        int row = tid * MacroForms;

        // The getter of the left operand writes what the right operand reads
        var source = new GetterCellSource { Value = x };
        var sum = new GetterCell(0);
        sum = source.NextCell + new GetterCell(source.Value);
        r[row] = sum.V;

        // The getter of the left operand reads what the right operand writes
        source = new GetterCellSource { Value = x };
        sum = source.Cell + TakeCell(ref source);
        r[row + 1] = sum.V;
    }
}

/// <summary>A struct whose ref-returning getter selects the next element of an array.</summary>
public struct GetterCursor
{
    public int[] Data;
    public int At;

    public ref int Next => ref Data[At++];
}

/// <summary>A value that is added by an operator macro.</summary>
public partial struct GetterCell
{
    public int V;

    public GetterCell(int v) => V = v;

    [GpuOperatorMacro(typeof(GetterCallEffectsDifferentialKernels), nameof(GetterCallEffectsDifferentialKernels.AddCells))]
    public static GetterCell operator +(GetterCell left, GetterCell right) => throw new GpuOnlyException();
}

/// <summary>A struct with getters that return an operand of an operator macro; <see cref="NextCell"/> changes it.</summary>
public struct GetterCellSource
{
    public int Value;

    public GetterCell Cell => new GetterCell(Value);

    public GetterCell NextCell => new GetterCell(++Value);
}

/// <summary>A struct with getters that return by value; <see cref="Next"/> changes it.</summary>
public struct GetterCounter
{
    public int Value;

    public int Current
    {
        get { return Value; }
    }

    public int Next => ++Value;

    public int this[int offset] => Value + offset;
}
