#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public ref partial struct KeptOperandParts
{
    public Span<int> Data;
    public Span<int> Other;
    public int N;

    public int M { get; set; }

    // The spans are lost at a barrier, and N is kept
    [GpuDeviceFunction]
    public int Reset(int n)
    {
        this = default;
        N = n;
        return 0;
    }

    [GpuDeviceFunction]
    public int SkipOne()
    {
        Data = Data.Slice(1);
        return Data[0];
    }
}

/// <summary>
/// An operand in front of a suspending call changes a by-value ref struct parameter, and the same statement reads the
/// parameter after the call: a value, which the frame keeps, or a span that the operand leaves as it was. A read of the
/// replaced span is CURI0039 on the state machines (<c>ParameterFieldAcrossStates.cu.cs</c>).
/// <see cref="KeptParameterDifferentialTests"/> gives the expected values.
/// </summary>
public static partial class KeptParameterOperandKernels
{
    public const int FormCount = 6;

    [GpuKernel]
    public static void OperandChangeKernel(int[] data, int[] other, int[] o)
    {
        int t = ThreadIndex.X;
        KeptOperandParts c = default;
        c.Data = data;
        c.Other = other;
        o[t * FormCount] = Value(c, t);
        o[t * FormCount + 1] = ValueBesideAReplacedSpan(c, t);
        o[t * FormCount + 2] = SpanBesideAReplacedSpan(c);
        o[t * FormCount + 3] = SpanReplacedByTheOther(c);
        o[t * FormCount + 4] = AutoProperty(c, t);
        o[t * FormCount + 5] = ValueOfAReplacedStruct(c);
    }

    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Add(int a, int b) => a + b;

    [GpuDeviceFunction]
    private static int Value(KeptOperandParts c, int t) => Add(c.N = t + 7, Wait(100)) + c.N;

    [GpuDeviceFunction]
    private static int ValueBesideAReplacedSpan(KeptOperandParts c, int t) =>
        Add((c.Data = c.Data.Slice(1))[0] + (c.N = t), Wait(100)) + c.N;

    [GpuDeviceFunction]
    private static int SpanBesideAReplacedSpan(KeptOperandParts c) => Add(c.SkipOne(), Wait(100)) + c.Other[0];

    // Other is replaced, and Data is read
    [GpuDeviceFunction]
    private static int SpanReplacedByTheOther(KeptOperandParts c) =>
        Add((c.Other = c.Data.Slice(1))[0], Wait(100)) + c.Data[0];

    [GpuDeviceFunction]
    private static int AutoProperty(KeptOperandParts c, int t) => Add(c.M = t + 5, Wait(100)) + c.M;

    [GpuDeviceFunction]
    private static int ValueOfAReplacedStruct(KeptOperandParts c) => Add(c.Reset(6), Wait(100)) + c.N;
}
