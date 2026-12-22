using System;
using Kassyi.Curius.Core;

namespace IrJumpCases;

public struct Resource : IDisposable
{
    public void Dispose()
    {
    }
}

public static class Jumps
{
    public static void BreakInFor(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            if (data[i] < 0)
            {
                break;
            }

            data[i]++;
        }
    }

    public static void ContinueInNestedLoops(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            int j = 0;
            while (j < n)
            {
                j++;
                if (data[j] == 0)
                {
                    continue;
                }

                data[j]--;
            }

            if (data[i] == 0)
            {
                continue;
            }

            data[i]++;
        }
    }

    public static void BreakOuter(int[] data, int n)
    {
        outer:
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                if (data[j] == i)
                {
                    break outer;
                }
            }
        }
    }

    public static void BreakInSwitchInLoop(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            switch (data[i])
            {
                case 0:
                    break;
                default:
                    data[i] = 1;
                    break;
            }
        }
    }

    public static void GotoCase(int[] data)
    {
        switch (data[0])
        {
            case 0:
                data[1] = 1;
                goto case 1;
            case 1:
                data[2] = 2;
                break;
        }
    }

    public static void ForwardGoto(int[] data)
    {
        if (data[0] > 0)
        {
            goto Done;
        }

        data[1] = 1;
        Done:
        data[2] = 2;
    }

    public static void BreakAfterUsingDeclaration(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            using var resource = new Resource();
            if (data[i] < 0)
            {
                break;
            }
        }
    }

    public static void BreakAfterLabeledUsingDeclaration(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            Held:
            using var resource = new Resource();
            if (data[i] < 0)
            {
                break;
            }
        }
    }

    public static void BreakAfterChainedLabeledUsingDeclaration(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            First:
            Second:
            using var resource = new Resource();
            if (data[i] < 0)
            {
                break;
            }
        }
    }

    public static void BreakInChecked(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            checked
            {
                data[i] = data[i] + 1;
                break;
            }
        }
    }

    public static void BreakInUnchecked(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            unchecked
            {
                data[i] = data[i] + 1;
                break;
            }
        }
    }

    public static unsafe void BreakInUnsafe(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            unsafe
            {
                data[i]++;
                break;
            }
        }
    }

    public static void GotoOutOfUsingBlock(int[] data)
    {
        Again:
        data[0]++;
        {
            using var resource = new Resource();
            if (data[0] < 10)
            {
                goto Again;
            }
        }
    }

    public static void UsingDeclarationAfterBreak(int[] data, int n)
    {
        for (int i = 0; i < n; i++)
        {
            if (data[i] < 0)
            {
                break;
            }

            using var resource = new Resource();
            data[i]++;
        }
    }

    public static void LabeledEmpty(int[] data)
    {
        if (data[0] > 0)
        {
            goto End;
        }

        data[0] = 1;
        End:
        ;
    }

    public static void LabeledStatement(int[] data, int x)
    {
        Top:
        x++;
        if (x < data.Length)
        {
            goto Top;
        }

        data[0] = x;
    }

    public static void LabelChain(int[] data, int i, int n)
    {
        A:
        B:
        i++;
        if (i < n)
        {
            goto B;
        }

        if (i < data.Length)
        {
            goto A;
        }

        data[0] = i;
    }

    public static void BreakInWhile(int[] data)
    {
        int i = 0;
        while (i < data.Length)
        {
            if (data[i] == 0)
            {
                break;
            }

            i++;
        }
    }
}
