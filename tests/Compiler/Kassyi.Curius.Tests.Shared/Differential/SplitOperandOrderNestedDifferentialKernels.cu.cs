#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels with a statement that reads an operand before a call that splits and writes it, one per statement of C# that
/// holds statements of its own: C# reads the operand first wherever the statement stands. Every thread works on its own
/// element and reaches every barrier, so the C# of each thread alone defines the result. Each kernel has a twin that
/// reads <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack models.
/// </summary>
public static partial class SplitOperandOrderNestedDifferentialKernels
{
    public const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static int Combine(int first, int second) => first * 3 + second;

    [GpuDeviceFunction]
    public static int WriteAndWait(int[] data, int t)
    {
        Gpu.SyncThreads();
        data[t] = 999;
        return 12;
    }

    [GpuDeviceFunction]
    public static int WriteAndWaitOut(int[] data, int t, out int written)
    {
        Gpu.SyncThreads();
        data[t] = 999;
        written = 12;
        return 12;
    }

    [GpuDeviceFunction]
    public static void Store(ref int target, int value) => target = value;

    [GpuDeviceFunction]
    public static int WriteAndReturn(int[] data, int t)
    {
        data[t] = 999;
        return 12;
    }

    [GpuDeviceFunction]
    public static int WriteReferenceAndWait(ref int target)
    {
        Gpu.SyncThreads();
        target = 999;
        return 12;
    }

    [GpuDeviceFunction]
    public static void SetAfterBarrier(ref int target, int value)
    {
        Gpu.SyncThreads();
        target = value;
    }

    [GpuDeviceFunction]
    public static unsafe int WriteAndWaitUnsafe(int[] data, int t)
    {
        Gpu.SyncThreads();
        data[t] = 999;
        return 12;
    }

    // The body of a while
    [GpuKernel]
    public static void WhileKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int k = 0;
        while (k < 2)
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            k++;
        }
    }

    [GpuKernel]
    public static void WhileWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int k = 0;
        while (k < 2)
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            k++;
        }
    }

    // The body of a do
    [GpuKernel]
    public static void DoKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int k = 0;
        do
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            k++;
        }
        while (k < 2);
    }

    [GpuKernel]
    public static void DoWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int k = 0;
        do
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            k++;
        }
        while (k < 2);
    }

    // The body of a for
    [GpuKernel]
    public static void ForKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    [GpuKernel]
    public static void ForWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    // A body without braces, which the temporaries need
    [GpuKernel]
    public static void ForWithoutBracesKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
            data[t] = Combine(data[t], WriteAndWait(data, t));
    }

    [GpuKernel]
    public static void ForWithoutBracesWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
            data[t] = Combine(data[t], WriteAndWait(data, t));
    }

    // The body of a foreach over an array
    [GpuKernel]
    public static void ForEachKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        foreach (int item in other)
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            data[t] += item;
        }
    }

    [GpuKernel]
    public static void ForEachWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        foreach (int item in other)
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            data[t] += item;
        }
    }

    // The lambda of an unrolled loop
    [GpuKernel]
    public static void ForUnrollKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 2, k =>
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        });
    }

    [GpuKernel]
    public static void ForUnrollWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 2, k =>
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        });
    }

    // The index of an unrolled loop in an operand and in a branch
    [GpuKernel]
    public static void ForUnrollIndexKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.ForUnroll(1, 2, k =>
        {
            data[t] = Combine(data[t] + k, WriteAndWait(data, t));
            if (k == 2)
            {
                data[t] = Combine(data[t] + k, WriteAndWait(data, t));
            }
        });
    }

    [GpuKernel]
    public static void ForUnrollIndexWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.ForUnroll(1, 2, k =>
        {
            data[t] = Combine(data[t] + k, WriteAndWait(data, t));
            if (k == 2)
            {
                data[t] = Combine(data[t] + k, WriteAndWait(data, t));
            }
        });
    }

    // The expression body of the lambda of an unrolled loop
    [GpuKernel]
    public static void ForUnrollExpressionKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 2, k => data[t] = Combine(data[t] + k, WriteAndWait(data, t)));
    }

    [GpuKernel]
    public static void ForUnrollExpressionWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 2, k => data[t] = Combine(data[t] + k, WriteAndWait(data, t)));
    }

    // The context of an unrolled loop, written by the call that splits
    [GpuKernel]
    public static void ForUnrollContextKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int sum = data[t];
        Gpu.ForUnroll(ref sum, 0, 2, (ref int c, int k) =>
        {
            c = Combine(c + k, WriteReferenceAndWait(ref c));
        });
        data[t] = sum;
    }

    [GpuKernel]
    public static void ForUnrollContextWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int sum = data[t];
        Gpu.ForUnroll(ref sum, 0, 2, (ref int c, int k) =>
        {
            c = Combine(c + k, WriteReferenceAndWait(ref c));
        });
        data[t] = sum;
    }

    // An unrolled loop in an unrolled loop, with the context and the index of the outer one
    [GpuKernel]
    public static void ForUnrollNestedKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int sum = data[t];
        Gpu.ForUnroll(ref sum, 0, 2, (ref int c, int j) =>
        {
            Gpu.ForUnroll(ref c, 0, 2, (ref int d, int k) =>
            {
                d = Combine(d + j * 2 + k, WriteReferenceAndWait(ref d));
            });
        });
        data[t] = sum;
    }

    [GpuKernel]
    public static void ForUnrollNestedWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int sum = data[t];
        Gpu.ForUnroll(ref sum, 0, 2, (ref int c, int j) =>
        {
            Gpu.ForUnroll(ref c, 0, 2, (ref int d, int k) =>
            {
                d = Combine(d + j * 2 + k, WriteReferenceAndWait(ref d));
            });
        });
        data[t] = sum;
    }

    // An unrolled loop in a section of a switch
    [GpuKernel]
    public static void ForUnrollInSwitchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                Gpu.ForUnroll(0, 2, k =>
                {
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                });
                break;
        }
    }

    [GpuKernel]
    public static void ForUnrollInSwitchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                Gpu.ForUnroll(0, 2, k =>
                {
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                });
                break;
        }
    }

    // The lambda of a grid-stride loop, whose index is the thread
    [GpuKernel]
    public static void GridStrideLoopKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.GridStrideLoop(32, i =>
        {
            data[i] = Combine(data[i] + i, Warp.ShuffleXorSync(Full, WriteAndReturn(data, i), 0));
        });
    }

    [GpuKernel]
    public static void GridStrideLoopWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.GridStrideLoop(32, i =>
        {
            data[i] = Combine(data[i] + i, Warp.ShuffleXorSync(Full, WriteAndReturn(data, i), 0));
        });
    }

    // The expression body of the lambda of a grid-stride loop
    [GpuKernel]
    public static void GridStrideLoopExpressionKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.GridStrideLoop(32, i =>
            data[i] = Combine(data[i] + i, Warp.ShuffleXorSync(Full, WriteAndReturn(data, i), 0)));
    }

    [GpuKernel]
    public static void GridStrideLoopExpressionWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.GridStrideLoop(32, i =>
            data[i] = Combine(data[i] + i, Warp.ShuffleXorSync(Full, WriteAndReturn(data, i), 0)));
    }

    // The statements between the syncs of a grid sync body
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            data[t] = Combine(data[t], WriteAndWait(data, t));
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
            data[t] = Combine(data[t], WriteAndWait(data, t));
        });
    }

    // The expression body of a grid sync
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyExpressionKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() => data[t] = Combine(data[t], WriteAndWait(data, t)));
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyExpressionWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() => data[t] = Combine(data[t], WriteAndWait(data, t)));
    }

    // The statements behind a return of a grid sync body, which run under a guard
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            data[t] = Combine(data[t], WriteAndWait(data, t));
            int value = Combine(data[t], WriteAndWait(data, t));
            data[t] = value;
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            data[t] = Combine(data[t], WriteAndWait(data, t));
            int value = Combine(data[t], WriteAndWait(data, t));
            data[t] = value;
        });
    }

    // A declaration of several locals after a return of the body, which the expansion splits into assignments
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnDeclaratorsKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            int one = 1, value = Combine(data[t], WriteAndWait(data, t)), next = Combine(value, WriteAndWait(data, t));
            data[t] = next + one - 1;
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnDeclaratorsWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            int one = 1, value = Combine(data[t], WriteAndWait(data, t)), next = Combine(value, WriteAndWait(data, t));
            data[t] = next + one - 1;
        });
    }

    // Statements that declare an out variable after a return of the body, which the expansion moves
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnOutKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            int value = Combine(data[t], WriteAndWaitOut(data, t, out var written));
            data[t] = value + written - 12;
            Store(ref data[t], Combine(data[t], WriteAndWaitOut(data, t, out var again)));
            data[t] += again - 12;
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnOutWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            int value = Combine(data[t], WriteAndWaitOut(data, t, out var written));
            data[t] = value + written - 12;
            Store(ref data[t], Combine(data[t], WriteAndWaitOut(data, t, out var again)));
            data[t] += again - 12;
        });
    }

    // The same in the expression body of a macro inside the body
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnOutExpressionKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            Gpu.ForUnroll(0, 2, k =>
                data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12);
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnOutExpressionWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (other.Length == 1)
            {
                return;
            }

            Gpu.ForUnroll(0, 2, k =>
                data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12);
        });
    }

    // A section of a switch with an out variable, whose scope is all the sections
    [GpuKernel]
    public static void SwitchSectionOutKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12;
                break;
            default:
                data[t] = -1;
                break;
        }
    }

    [GpuKernel]
    public static void SwitchSectionOutWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12;
                break;
            default:
                data[t] = -1;
                break;
        }
    }

    // A body without braces with an out variable, whose scope is the body
    [GpuKernel]
    public static void ForWithoutBracesOutKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12;
    }

    [GpuKernel]
    public static void ForWithoutBracesOutWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12;
    }

    // The same for a while
    [GpuKernel]
    public static void WhileWithoutBracesOutKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int k = 0;
        while (k++ < 2)
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12;
    }

    [GpuKernel]
    public static void WhileWithoutBracesOutWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int k = 0;
        while (k++ < 2)
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12;
    }

    // The expression body of Gpu.SyncGrid with an out variable
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyOutExpressionKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12);
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyOutExpressionWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12);
    }

    // The expression body of a macro, whose out variable is declared in each copy of the body
    [GpuKernel]
    public static void ForUnrollOutExpressionKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 2, k =>
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12);
    }

    [GpuKernel]
    public static void ForUnrollOutExpressionWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.ForUnroll(0, 2, k =>
            data[t] = Combine(data[t], WriteAndWaitOut(data, t, out var written)) + written - 12);
    }

    // The condition of an if whose branch holds a macro that is expanded
    [GpuKernel]
    public static void IfWithForUnrollBranchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        if (Combine(data[t], WriteAndWait(data, t)) < 2000)
        {
            Gpu.ForUnroll(0, 2, k =>
            {
                data[t] = Combine(data[t], WriteAndWait(data, t));
            });
        }
    }

    [GpuKernel]
    public static void IfWithForUnrollBranchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        if (Combine(data[t], WriteAndWait(data, t)) < 2000)
        {
            Gpu.ForUnroll(0, 2, k =>
            {
                data[t] = Combine(data[t], WriteAndWait(data, t));
            });
        }
    }

    // The condition of an if with a return in the body of a phase
    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnIfKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (Combine(data[t], WriteAndWait(data, t)) > 2000)
            {
                data[t] = -1;
                return;
            }

            data[t] = 5;
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void SyncGridBodyReturnIfWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            if (Combine(data[t], WriteAndWait(data, t)) > 2000)
            {
                data[t] = -1;
                return;
            }

            data[t] = 5;
        });
    }

    // A statement with a label that a goto jumps back to
    [GpuKernel]
    public static void LabeledKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int k = 0;
        Again: data[t] = Combine(data[t], WriteAndWait(data, t));
        if (++k < 2)
        {
            goto Again;
        }
    }

    [GpuKernel]
    public static void LabeledWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int k = 0;
        Again: data[t] = Combine(data[t], WriteAndWait(data, t));
        if (++k < 2)
        {
            goto Again;
        }
    }

    // A label inside a loop
    [GpuKernel]
    public static void LabeledInForKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            int j = 0;
            Again: data[t] = Combine(data[t], WriteAndWait(data, t));
            if (++j < 2)
            {
                goto Again;
            }
        }
    }

    [GpuKernel]
    public static void LabeledInForWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            int j = 0;
            Again: data[t] = Combine(data[t], WriteAndWait(data, t));
            if (++j < 2)
            {
                goto Again;
            }
        }
    }

    // A section of a switch, and the default section behind a goto
    [GpuKernel]
    public static void SwitchSectionKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                data[t] = Combine(data[t], WriteAndWait(data, t));
                goto default;
            case 1:
                data[t] = -1;
                break;
            default:
                data[t] = Combine(data[t], WriteAndWait(data, t));
                break;
        }
    }

    [GpuKernel]
    public static void SwitchSectionWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                data[t] = Combine(data[t], WriteAndWait(data, t));
                goto default;
            case 1:
                data[t] = -1;
                break;
            default:
                data[t] = Combine(data[t], WriteAndWait(data, t));
                break;
        }
    }

    // A switch in a loop
    [GpuKernel]
    public static void SwitchInForKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 3; k++)
        {
            switch (k)
            {
                case 0:
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                    break;
                case 1:
                    continue;
                default:
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                    break;
            }
        }
    }

    [GpuKernel]
    public static void SwitchInForWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 3; k++)
        {
            switch (k)
            {
                case 0:
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                    break;
                case 1:
                    continue;
                default:
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                    break;
            }
        }
    }

    // A loop in a section of a switch
    [GpuKernel]
    public static void ForInSwitchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                for (int k = 0; k < 2; k++)
                {
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                }

                break;
        }
    }

    [GpuKernel]
    public static void ForInSwitchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                for (int k = 0; k < 2; k++)
                {
                    data[t] = Combine(data[t], WriteAndWait(data, t));
                }

                break;
        }
    }

    // A switch in a section of a switch
    [GpuKernel]
    public static void SwitchInSwitchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                switch (data.Length)
                {
                    case 32:
                        data[t] = Combine(data[t], WriteAndWait(data, t));
                        break;
                }

                data[t] = Combine(data[t], WriteAndWait(data, t));
                break;
        }
    }

    [GpuKernel]
    public static void SwitchInSwitchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                switch (data.Length)
                {
                    case 32:
                        data[t] = Combine(data[t], WriteAndWait(data, t));
                        break;
                }

                data[t] = Combine(data[t], WriteAndWait(data, t));
                break;
        }
    }

    // An unsafe block; its callee is unsafe too, since the two must agree (#1253)
    [GpuKernel]
    public static void UnsafeKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        unsafe
        {
            data[t] = Combine(data[t], WriteAndWaitUnsafe(data, t));
        }
    }

    [GpuKernel]
    public static void UnsafeWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        unsafe
        {
            data[t] = Combine(data[t], WriteAndWaitUnsafe(data, t));
        }
    }

    // A checked and an unchecked block (#3150)
    [GpuKernel]
    public static void CheckedKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        checked
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    [GpuKernel]
    public static void CheckedWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        checked
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    [GpuKernel]
    public static void UncheckedKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        unchecked
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    [GpuKernel]
    public static void UncheckedWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        unchecked
        {
            data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    // The condition and a branch of an if in a loop
    [GpuKernel]
    public static void IfInForKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            if (Combine(data[t], WriteAndWait(data, t)) >= 12)
                data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    [GpuKernel]
    public static void IfInForWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            if (Combine(data[t], WriteAndWait(data, t)) >= 12)
                data[t] = Combine(data[t], WriteAndWait(data, t));
        }
    }

    // A local declared in one section and assigned in another
    [GpuKernel]
    public static void DeclarationInSwitchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                int value = Combine(data[t], WriteAndWait(data, t));
                data[t] = value;
                goto case 1;
            case 1:
                value = 7;
                data[t] += value;
                break;
        }
    }

    [GpuKernel]
    public static void DeclarationInSwitchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        switch (other.Length)
        {
            case 32:
                int value = Combine(data[t], WriteAndWait(data, t));
                data[t] = value;
                goto case 1;
            case 1:
                value = 7;
                data[t] += value;
                break;
        }
    }

    // A warp shuffle whose value writes the operand read before it
    [GpuKernel]
    public static void ShuffleInForKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            data[t] = Combine(data[t], Warp.ShuffleXorSync(Full, WriteAndReturn(data, t), 0));
        }
    }

    [GpuKernel]
    public static void ShuffleInForWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            data[t] = Combine(data[t], Warp.ShuffleXorSync(Full, WriteAndReturn(data, t), 0));
        }
    }

    // The index of a ref element replaces the array of the element
    [GpuKernel]
    public static void ReceiverInForKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 1; k++)
        {
            int[] d = data;
            SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5 + k);
        }
    }

    [GpuKernel]
    public static void ReceiverInForWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        for (int k = 0; k < 1; k++)
        {
            int[] d = data;
            SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5 + k);
        }
    }

    // The same receiver in a section of a switch
    [GpuKernel]
    public static void ReceiverInSwitchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int k = 0;
        switch (other.Length)
        {
            case 32:
                int[] d = data;
                SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5 + k);
                break;
        }
    }

    [GpuKernel]
    public static void ReceiverInSwitchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int k = 0;
        switch (other.Length)
        {
            case 32:
                int[] d = data;
                SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5 + k);
                break;
        }
    }
}
