#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public unsafe struct OrderedBuffer
{
    public fixed int D[4];
}

/// <summary>
/// One argument passes a struct by value and another one writes an element of its fixed-size buffer, by the name of the
/// struct or through a pointer. Every form starts with 5 in the element, or writes the 5 itself, and the other write is 9.
/// </summary>
public static unsafe partial class FixedBufferOrderKernels
{
    public const int FormCount = 6;

    [GpuKernel]
    public static void FixedBufferOrderKernel(int[] o, int x)
    {
        o[0] = WriteFirst(x);
        o[1] = ReadFirst(x);
        o[2] = ThroughAPointer(x);
        o[3] = PassedAsAPointer(x);
        o[4] = InParentheses(x);
        o[5] = TwoElements(x);
    }

    [GpuDeviceFunction]
    private static int WriteThenRead(int v, OrderedBuffer b) => v * 10 + b.D[0];

    [GpuDeviceFunction]
    private static int ReadThenWrite(OrderedBuffer b, int v) => b.D[0] * 10 + v;

    [GpuDeviceFunction]
    private static int Digits(int a, int b, int c) => a * 100 + b * 10 + c;

    [GpuDeviceFunction]
    private static int Store(int* p)
    {
        p[0] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    private static int WriteFirst(int x)
    {
        OrderedBuffer s = default;
        return WriteThenRead(s.D[0] = x, s);
    }

    [GpuDeviceFunction]
    private static int ReadFirst(int x)
    {
        OrderedBuffer s = default;
        s.D[0] = x;
        return ReadThenWrite(s, s.D[0] = 9);
    }

    [GpuDeviceFunction]
    private static int ThroughAPointer(int x)
    {
        OrderedBuffer s = default;
        s.D[0] = x;
        int* p = s.D;
        return ReadThenWrite(s, Store(p));
    }

    [GpuDeviceFunction]
    private static int PassedAsAPointer(int x)
    {
        OrderedBuffer s = default;
        s.D[0] = x;
        return ReadThenWrite(s, Store(s.D));
    }

    [GpuDeviceFunction]
    private static int InParentheses(int x)
    {
        OrderedBuffer s = default;
        s.D[0] = x;
        return ReadThenWrite(s, (s.D)[0] = 9);
    }

    [GpuDeviceFunction]
    private static int TwoElements(int x)
    {
        OrderedBuffer s = default;
        s.D[1] = x;
        return Digits(s.D[1], s.D[1] += 1, s.D[1]);
    }
}
