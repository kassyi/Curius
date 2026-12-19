// ReSharper disable All
#pragma warning disable CS0162, CS0164, CS8321 // The calls under test are unreachable, and one local function is never called
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.Shared.Core;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// Kernels whose local function is written in front of the declaration of a local that it captures: the first use of the
/// function is above the declaration (here in unreachable code), or a <c>goto</c> jumps over the place of the function.
/// C++ names a lambda after its definition, so the captured local must be declared before the lambda, whatever the form
/// of its declaration.
/// </summary>
public static partial class LocalFunctionAheadKernels
{
    [GpuDeviceFunction]
    public static void MakeValue(out int value) => value = 9;

    [GpuDeviceFunction]
    public static bool TryMake(int x, out int value)
    {
        value = x + 9;
        return x >= 0;
    }

    // A stack array that the local function reads
    [GpuKernel]
    public static void StackArrayKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        int[] st = new int[4];
        st[1] = 9;
        data[tid] += Captured();

        int Captured() => st[1];
    }

    // The array is created again on every iteration, so it is zero again each time
    [GpuKernel]
    public static void StackArrayInLoopKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        for (int i = 0; i < 3; i++)
        {
            if (false)
            {
                data[tid] = Captured();
            }

            int[] st = new int[2];
            st[0]++;
            data[tid] += Captured();

            int Captured() => st[0];
        }
    }

    // An array with an initializer: the elements are assigned where C# evaluates them
    [GpuKernel]
    public static void ArrayInitializerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        int[] st = { 1, 2, tid };
        data[tid] += Captured();

        int Captured() => st[2];
    }

    // The initializer is evaluated on every iteration
    [GpuKernel]
    public static void ArrayInitializerInLoopKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            if (false)
            {
                data[tid] = Captured();
            }

            int[] st = new int[3] { i, i + 1, 7 };
            st[0] += 5;
            data[tid] += Captured();

            int Captured() => st[0] * 100 + st[1] * 10 + st[2];
        }
    }

    [GpuKernel]
    public static void CollectionExpressionKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        int[] st = [tid, 5, 6];
        data[tid] += Captured();

        int Captured() => st[1];
    }

    // An array of tuples
    [GpuKernel]
    public static void TupleArrayKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        (int A, int B)[] st = new (int A, int B)[2];
        st[1].B = 9;
        data[tid] += Captured();

        int Captured() => st[1].B;
    }

    // A pointer to stack memory
    [GpuKernel]
    public static unsafe void StackAllocPointerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        int* st = stackalloc int[4];
        st[1] = 9;
        data[tid] += Captured();

        int Captured() => st[1];
    }

    // The pointer moves after the memory is filled
    [GpuKernel]
    public static unsafe void StackAllocInitializerPointerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        int* st = stackalloc int[] { 3, tid + 4 };
        st++;
        data[tid] += Captured();

        int Captured() => st[0];
    }

    // An out variable of an expression statement
    [GpuKernel]
    public static void OutVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        MakeValue(out int st);
        data[tid] += Captured();

        int Captured() => st;
    }

    // An out variable of an if condition is in scope after the if
    [GpuKernel]
    public static void IfOutVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        if (!TryMake(tid, out int st))
        {
            return;
        }

        data[tid] += Captured();

        int Captured() => st;
    }

    [GpuKernel]
    public static void DeconstructionKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        var (a, b) = (tid + 9, 4);
        data[tid] += Captured();

        int Captured() => a * 10 + b;
    }

    // A pattern variable of an if condition is in scope after the if
    [GpuKernel]
    public static void PatternVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (false)
        {
            data[tid] = Captured();
        }

        if (!(data[tid] is int st && st > -1))
        {
            return;
        }

        data[tid] += Captured();

        int Captured() => st + 1;
    }

    // The declaration carries a label that only a jump reaches
    [GpuKernel]
    public static void LabeledArrayAfterDeadGotoKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        goto Start;
    Dead:
        data[tid] = Captured();
    Start:
        int[] st = new int[4];
        st[1] = 9;
        data[tid] += Captured();

        int Captured() => st[1];
    }

    // The first use is in a switch section that also declares the captured local
    [GpuKernel]
    public static void SwitchSectionArrayKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        switch (tid & 1)
        {
            case 0:
                if (false)
                {
                    data[tid] = Captured();
                }

                int[] st = new int[4];
                st[1] = 9;
                data[tid] += Captured();
                break;

                int Captured() => st[1];
            default:
                data[tid] = 1;
                break;
        }
    }

    // The variable of a while condition and of an arm of a switch expression stays in its own scope
    [GpuKernel]
    public static void NarrowScopesKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        int n = 0;
        if (false)
        {
            data[tid] = Captured();
        }

        TryMake(tid, out int st);
        while (TryMake(n - 2, out int w) == false)
        {
            n++;
            data[tid] += w;
        }

        int arm = tid switch
        {
            0 => data[tid] is int v ? v : 0,
            _ => 1,
        };
        data[tid] += arm + Captured();

        int Captured() => st;
    }

    // An out variable of one switch section is assigned and used in another
    [GpuKernel]
    public static void SwitchIfOutVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        switch (tid)
        {
            case 0:
                if (!TryMake(tid, out int st))
                {
                    break;
                }

                data[tid] = st;
                break;
            default:
                st = 4;
                data[tid] = st;
                break;
        }
    }

    [GpuKernel]
    public static void SwitchIfPatternVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        switch (tid)
        {
            case 0:
                if (!(data[tid] is int st))
                {
                    break;
                }

                data[tid] = st + 1;
                break;
            default:
                st = 4;
                data[tid] = st;
                break;
        }
    }

    // The variable is declared by a labeled statement
    [GpuKernel]
    public static void SwitchLabeledOutVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        switch (tid)
        {
            case 0:
                if (data[0] > 50)
                {
                    goto L;
                }

                data[tid] = 1;
            L:
                TryMake(tid, out int st);
                data[tid] = st;
                break;
            default:
                st = 4;
                data[tid] = st;
                break;
        }
    }

    // The variable is declared in the expression of an inner switch
    [GpuKernel]
    public static void SwitchInnerSwitchKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        switch (tid)
        {
            case 0:
                switch (TryMake(tid, out int st))
                {
                    case true:
                        data[tid] = st;
                        break;
                    default:
                        data[tid] = 0;
                        break;
                }

                break;
            default:
                st = 4;
                data[tid] = st;
                break;
        }
    }

    // A labeled statement declares the variable that the function captures
    [GpuKernel]
    public static void LabeledOutVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        goto Start;
    Dead:
        data[tid] = Captured();
    Start:
        TryMake(tid, out int st);
        data[tid] += Captured();

        int Captured() => st;
    }

    // A goto jumps over the statement that C++ writes the lambda in front of
    [GpuKernel]
    public static void JumpOverFunctionKernel(int[] data)
    {
        if (data[0] == 3)
        {
            goto Skip;
        }

        data[0] = Add(1);
    Skip:
        data[1] = Add(2);

        int Add(int x) => x + data[2];
    }

    // The function is already declared above the goto's target
    [GpuKernel]
    public static void JumpOverDeclaredFunctionKernel(int[] data)
    {
        if (data[0] == 3)
        {
            goto Skip;
        }

        data[0] = 1;
        int Add(int x) => x + data[2];
    Skip:
        data[1] = Add(2);
    }

    // The function that the jumped-over statement uses calls another function and captures a local
    [GpuKernel]
    public static void JumpOverFunctionChainKernel(int[] data)
    {
        int k = data[3];
        if (data[0] == 3)
        {
            goto Skip;
        }

        data[0] = Outer(1);
    Skip:
        data[1] = Outer(2);

        int Outer(int x) => Inner(x) + k;
        int Inner(int x) => x * data[2];
    }

    // A backward jump does not skip the lambda
    [GpuKernel]
    public static void JumpBackKernel(int[] data)
    {
        int n = 0;
    Again:
        data[n] = Add(n);
        if (++n < 3)
        {
            goto Again;
        }

        int Add(int x) => x + data[3];
    }

    // A goto jumps over the declaration of a stack array. C++ forbids a jump past a declaration with an initializer, so the
    // storage is declared first and filled where C# evaluates the initializer
    [GpuKernel]
    public static void JumpOverArrayKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (data[tid] > 100)
        {
            goto End;
        }

        int[] st = new int[4];
        st[1] = 9;
        data[tid] += st[1];
    End:
        data[tid]++;
    }

    [GpuKernel]
    public static void JumpOverArrayInitializerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (data[tid] > 100)
        {
            goto End;
        }

        int[] st = { 1, 2, tid };
        data[tid] += st[1];
    End:
        data[tid]++;
    }

    [GpuKernel]
    public static void JumpOverSpanInitializerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (data[tid] > 100)
        {
            goto End;
        }

        Span<int> st = stackalloc int[] { 1, 2, tid };
        data[tid] += st[1];
    End:
        data[tid]++;
    }

    [GpuKernel]
    public static void JumpOverReadOnlySpanInitializerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (data[tid] > 100)
        {
            goto End;
        }

        ReadOnlySpan<int> st = stackalloc int[] { 1, 2, tid };
        data[tid] += st[1];
    End:
        data[tid]++;
    }

    [GpuKernel]
    public static unsafe void JumpOverPointerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (data[tid] > 100)
        {
            goto End;
        }

        int* st = stackalloc int[4];
        st[1] = 9;
        data[tid] += st[1];
    End:
        data[tid]++;
    }

    [GpuKernel]
    public static unsafe void JumpOverPointerInitializerKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (data[tid] > 100)
        {
            goto End;
        }

        int* st = stackalloc int[] { 1, 2, tid };
        data[tid] += st[1];
    End:
        data[tid]++;
    }
}
