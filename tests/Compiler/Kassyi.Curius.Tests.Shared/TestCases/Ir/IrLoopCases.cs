using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace IrLoopCases;

[InlineArray(4)]
public struct Buffer4
{
    private int _element0;
}

public struct BufferHolder
{
    public Buffer4 Buffer;
}

public readonly struct Meters(int value)
{
    public int Value { get; } = value;

    public static implicit operator Meters(int value) => new(value);
}

public struct Counter
{
    private int _left;

    public Counter(int count) => _left = count;

    public readonly Counter GetEnumerator() => this;

    public readonly int Current => _left;

    public bool MoveNext() => --_left >= 0;
}

public static class Loops
{
    public static void For(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            data[i] = i;
        }
    }

    public static void ForTwoDeclarators(int[] data, int n)
    {
        for (int i = 0, j = n - 1; i < j; i++, j--)
        {
            data[i] = data[j];
        }
    }

    public static void ForExpressions(int[] data, int n)
    {
        int i;
        int j;
        for (i = 0, j = 1; i < n; i++, j++)
        {
            data[i] = j;
        }
    }

    public static void ForEver(int[] data)
    {
        for (;;)
        {
            if (data[0] > 10)
            {
                break;
            }

            data[0]++;
        }
    }

    public static void ForConditionLocal(int[] data)
    {
        for (int i = 0; TryNext(data, out var next) && i < next; i++)
        {
            data[i] = next;
        }
    }

    public static void ForOutVarIncrementor(int[] data)
    {
        for (int i = 0; i < data.Length; TryNext(data, out var skipped))
        {
            data[i] = i;
            i++;
        }
    }

    public static void ForPatternIncrementor(int[] data, object step)
    {
        for (int i = 0; i < data.Length; i += step is int y ? y : 1)
        {
            data[i] = i;
        }
    }

    public static void ForSplitInIncrementor(int[] data, int n, int x)
    {
        Gpu.SyncThreads();
        int i;
        for (i = 0; i < n; i += Warp.ShuffleSync(0xffffffffu, x, 0))
        {
            data[i] = i;
        }
    }

    public static void ForBarrierInBefore(int[] data, int n)
    {
        int i = 0;
        for (Gpu.SyncThreads(); i < n; i++)
        {
            data[i] = i;
        }
    }

    public static void ForShuffleInCondition(int[] data, int x)
    {
        for (int i = 0; Warp.ShuffleSync(0xffffffffu, x, 0) > data[i]; i++)
        {
            data[i]++;
        }
    }

    public static void DoSplitInCondition(int[] data, int x)
    {
        Gpu.SyncThreads();
        do
        {
            data[0]--;
        } while (Warp.ShuffleSync(0xffffffffu, x, 0) > data[0]);
    }

    public static void DoShuffleInCondition(int[] data, int x)
    {
        do
        {
            data[0]--;
        } while (Warp.ShuffleSync(0xffffffffu, x, 0) > data[0]);
    }

    public static void ForEachShuffleInCollection(int[][] rows, int x)
    {
        foreach (var value in rows[Warp.ShuffleSync(0xffffffffu, x, 0)])
        {
            rows[0][0] += value;
        }
    }

    public static void ForEachArray(int[] data, int[] sum)
    {
        foreach (var value in data)
        {
            sum[0] += value;
        }
    }

    public static void ForEachSpan(int[] data, int[] sum)
    {
        Span<int> span = data;
        foreach (var value in span)
        {
            sum[0] += value;
        }
    }

    public static void ForEachReadOnlySpan(int[] data, int[] sum)
    {
        ReadOnlySpan<int> span = data;
        foreach (int value in span)
        {
            sum[0] += value;
        }
    }

    public static void ForEachInlineArray(int[] sum)
    {
        var buffer = new Buffer4();
        foreach (int item in buffer)
        {
            sum[0] += item;
        }
    }

    public static void ForEachInlineArrayField(BufferHolder holder, int[] sum)
    {
        foreach (int item in holder.Buffer)
        {
            sum[0] += item;
        }
    }

    public static void ForEachRefElement(int[] data)
    {
        foreach (ref var element in data.AsSpan())
        {
            element = 1;
        }
    }

    public static void ForEachString(string text, int[] sum)
    {
        foreach (var letter in text)
        {
            sum[0] += letter;
        }
    }

    public static void ForEachSegment(int[] data, int[] sum)
    {
        foreach (var value in new ArraySegment<int>(data))
        {
            sum[0] += value;
        }
    }

    public static void ForEachStructEnumerator(int[] sum)
    {
        foreach (var value in new Counter(3))
        {
            sum[0] += value;
        }
    }

    public static void ForEachDeconstruction((int, int)[] pairs, int[] sum)
    {
        foreach (var (a, b) in pairs)
        {
            sum[0] += a + b;
        }
    }

    public static void ForEachNarrowing(int[] ints, int[] sum)
    {
        foreach (byte b in ints)
        {
            sum[0] += b;
        }
    }

    public static void ForEachUserConversion(int[] ints, int[] sum)
    {
        foreach (Meters m in ints)
        {
            sum[0] += m.Value;
        }
    }

    public static void ForEachRvalueInlineArray(int[] sum)
    {
        foreach (int item in MakeBuffer())
        {
            sum[0] += item;
        }
    }

    public static void ForEachCollectionDeclaresLocal(int[] data, int[] sum)
    {
        foreach (var value in Make(data, out var count))
        {
            sum[0] += value + count;
        }
    }

    public static void ForEachInts(int[] ints, int[] sum)
    {
        foreach (int x in ints)
        {
            sum[0] += x;
        }
    }

    public static void ForEachStrings(string[] strings, int[] sum)
    {
        foreach (var x in strings)
        {
            sum[0] += x.Length;
        }
    }

    public static void ForEachJagged(int[][] jagged, int[] sum)
    {
        foreach (var row in jagged)
        {
            foreach (var x in row)
            {
                sum[0] += x;
            }
        }
    }

    private static bool TryNext(int[] data, out int next)
    {
        next = data[0] - 1;
        return next > 0;
    }

    private static Buffer4 MakeBuffer() => new();

    private static int[] Make(int[] data, out int count)
    {
        count = data.Length;
        return data;
    }
}
