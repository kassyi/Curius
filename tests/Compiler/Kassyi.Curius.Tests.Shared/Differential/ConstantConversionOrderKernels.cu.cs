#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public enum ConstantConversionForm
{
    Argument,
    Parenthesized,
    ConstantExpression,
    LocalConstant,
    NamedInOrder,
    TwoConstants,
    NullConstant,
    NullableParameter,
    InParameter,
    Assignment,
    Deconstruction,
    AfterTheRead,
    NamedAfterTheRead
}

/// <summary>A value made by a conversion that writes memory, which it finds through shared memory.</summary>
public struct WritingMark
{
    public int A;

    public static implicit operator WritingMark(int x)
    {
        ConstantConversionOrderKernels.Write();
        WritingMark mark = default;
        mark.A = x;
        return mark;
    }
}

/// <summary>As <see cref="WritingMark"/>, from a constant that may be null.</summary>
public struct WritingNullableMark
{
    public int A;

    public static implicit operator WritingNullableMark(int? x)
    {
        ConstantConversionOrderKernels.Write();
        WritingNullableMark mark = default;
        mark.A = x.HasValue ? 1 : 7;
        return mark;
    }
}

public static unsafe partial class ConstantConversionOrderKernels
{
    [GpuDeviceFunction]
    private static long Address(int store, long value)
    {
        var shared = new SharedMemory<long>(1);
        if (store == 1)
        {
            shared[0] = value;
        }

        return shared[0];
    }

    [GpuDeviceFunction]
    public static void Write() => *(int*)Address(0, 0) = 9;

    // m[0] = 7, which the conversion changes to 9, and m[1] = 5
    [GpuDeviceFunction]
    private static int* Start(int[] memory)
    {
        fixed (int* m = &memory[0])
        {
            m[0] = 7;
            m[1] = 5;
            Address(1, (long)m);
            return m;
        }
    }

    [GpuDeviceFunction]
    private static int Join(WritingMark x, int y)
    {
        Gpu.SyncThreads();
        return x.A * 10 + y;
    }

    [GpuDeviceFunction]
    private static int JoinLast(int x, WritingMark y)
    {
        Gpu.SyncThreads();
        return x * 10 + y.A;
    }

    [GpuDeviceFunction]
    private static int JoinThree(WritingMark x, WritingMark y, int z)
    {
        Gpu.SyncThreads();
        return x.A * 100 + y.A * 10 + z;
    }

    [GpuDeviceFunction]
    private static int JoinNull(WritingNullableMark x, int y)
    {
        Gpu.SyncThreads();
        return x.A * 10 + y;
    }

    [GpuDeviceFunction]
    private static int JoinNullable(WritingMark? x, int y)
    {
        Gpu.SyncThreads();
        return x.GetValueOrDefault().A * 10 + y;
    }

    [GpuDeviceFunction]
    private static int JoinIn(in WritingMark x, int y)
    {
        Gpu.SyncThreads();
        return x.A * 10 + y;
    }

    [GpuKernel]
    public static void ConstantConversionKernel(int[] o, int[] memory, int form)
    {
        int* m = Start(memory);
        switch ((ConstantConversionForm)form)
        {
            case ConstantConversionForm.Argument:
                o[0] = Join(1, m[0]);
                break;
            case ConstantConversionForm.Parenthesized:
                o[0] = Join((1), m[0]);
                break;
            case ConstantConversionForm.ConstantExpression:
                o[0] = Join(3 - 2, m[0]);
                break;
            case ConstantConversionForm.LocalConstant:
                const int one = 1;
                o[0] = Join(one, m[0]);
                break;
            case ConstantConversionForm.NamedInOrder:
                o[0] = Join(x: 1, y: m[0]);
                break;
            case ConstantConversionForm.TwoConstants:
                o[0] = JoinThree(1, 2, m[0]);
                break;
            case ConstantConversionForm.NullConstant:
                o[0] = JoinNull(null, m[0]);
                break;
            case ConstantConversionForm.NullableParameter:
                o[0] = JoinNullable(1, m[0]);
                break;
            case ConstantConversionForm.InParameter:
                o[0] = JoinIn(1, m[0]);
                break;
            case ConstantConversionForm.Assignment:
                int q = m[1];
                int r = Join(1, m[0]);
                o[0] = q * 100 + r;
                break;
            case ConstantConversionForm.Deconstruction:
                int first;
                int second;
                (first, second) = (m[1], Join(1, m[0]));
                o[0] = first * 100 + second;
                break;
            case ConstantConversionForm.AfterTheRead:
                o[0] = JoinLast(m[0], 1);
                break;
            case ConstantConversionForm.NamedAfterTheRead:
                o[0] = Join(y: m[0], x: 1);
                break;
        }
    }

    // The active mask makes the stack models split the call as the state machine does
    [GpuKernel]
    public static void ConstantConversionWithActiveMaskKernel(int[] o, int[] memory)
    {
        int* m = Start(memory);
        o[0] = Join(1, m[0]);
        if (Warp.ActiveMask() == 0)
        {
            o[0] = -1;
        }
    }
}
