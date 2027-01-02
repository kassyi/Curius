// Forms that the kernels cannot run for their value, or whose cause is easier to see in the verdict
using System;
using Kassyi.Curius.Core;

namespace ArgumentOrderCases;

public static unsafe partial class Cases
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;

    [GpuDeviceFunction]
    static int Length(Span<int> s) => s.Length;

    [GpuDeviceFunction]
    static int F_LoopWithoutCondition(int n)
    {
        while (true)
        {
            if (--n <= 0)
            {
                return 3;
            }
        }
    }

    [GpuDeviceFunction]
    static int F_ForWithoutCondition(int n)
    {
        for (;;)
        {
            if (--n <= 0)
            {
                return 3;
            }
        }
    }

    [GpuDeviceFunction]
    static int F_BackwardGoto(int n)
    {
    again:
        if (--n > 0)
        {
            goto again;
        }

        return 3;
    }

    [GpuDeviceFunction]
    static int F_LoopWithCondition(int n)
    {
        while (n > 0)
        {
            n--;
        }

        return 3;
    }

    // The length is evaluated, although a stackalloc names a type
    [GpuDeviceFunction]
    static int C_StackallocLength(int v) => Two(Length(stackalloc int[v]), v = 9);

    [GpuDeviceFunction]
    static int C_ElementAfterNullTest(int[]? a) => Two(a?[1] ?? 3, a![1] = 9);

    [GpuDeviceFunction]
    static int C_WriteBeforeElementAfterNullTest(int[]? a) => Two(a![1] = 9, a?[1] ?? 3);

    [GpuDeviceFunction]
    static int C_LoopThenDivision(int n, int z) => Two(F_LoopWithoutCondition(n), 10 / z);

    [GpuDeviceFunction]
    static int C_LoopThenLocal(int n, int v) => Two(F_LoopWithoutCondition(n), v);

    // The local that the function captures is declared in the caller, not in the body that is classified
    [GpuDeviceFunction]
    static int C_LocalFunctionWritesLocal(int x)
    {
        int v = x;
        int Write()
        {
            v = 9;
            return 1;
        }

        return Two(v, Write());
    }

    [GpuDeviceFunction]
    static int C_LambdaWritesLocal(int x)
    {
        int v = x;
        Func<int> write = () =>
        {
            v = 9;
            return 1;
        };
        return Two(v, write());
    }

    // The receiver is a copy, so only what the library function does to the span is left
    [GpuDeviceFunction]
    static int F_FormatOfVariable(Span<char> s, int n) => n.TryFormat(s, out int w) ? w : 0;

    public sealed class Box
    {
        public int F;
    }

    // A null test counts as an operand that may throw, so the order holds even without the read of the member
    [GpuDeviceFunction]
    static int C_MemberAfterNullTest(Box? b, Box c) => Two(b?.F ?? 3, c.F = 9);
}
