using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels whose lanes reach a warp collective a different number of times in the passes of a loop (#2131): the lanes
/// that meet are the ones in the same pass of every loop around the call, not the ones that reached the call equally
/// often.
/// </summary>
public static partial class WarpIterationRendezvousKernels
{
    // A shuffle of the lanes whose bit i is set, in pass i: lane 3 reaches it in both passes, lane 2 in the second only
    [GpuKernel]
    public static void ShuffleCountInLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int i = 0; i < 2; i++)
        {
            if (((t >> i) & 1) == 1)
            {
                uint mask = i == 0 ? 0xAAAAAAAAu : 0xCCCCCCCCu;
                v += Warp.ShuffleXorSync(mask, v, 2 >> i);
            }
        }

        output[t] = v;
    }

    // The same, with the mask of Warp.ActiveMask()
    [GpuKernel]
    public static void ShuffleCountActiveMaskKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int i = 0; i < 2; i++)
        {
            if (((t >> i) & 1) == 1)
            {
                uint mask = Warp.ActiveMask();
                v += Warp.ShuffleXorSync(mask, v, 2 >> i);
            }
        }

        output[t] = v;
    }

    // A full-warp shuffle in a loop that every lane runs equally often
    [GpuKernel]
    public static void UniformLoopShuffleKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int k = 0; k < 3; k++)
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v + 100 * k, 1);
        }

        output[t] = v;
    }

    // The collective of ShuffleCountInLoopKernel in a device function
    [GpuDeviceFunction]
    public static int XorStep(uint mask, int v, int delta) => Warp.ShuffleXorSync(mask, v, delta);

    [GpuKernel]
    public static void ShuffleCountInDeviceFunctionKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int i = 0; i < 2; i++)
        {
            if (((t >> i) & 1) == 1)
            {
                uint mask = i == 0 ? 0xAAAAAAAAu : 0xCCCCCCCCu;
                v += XorStep(mask, v, 2 >> i);
            }
        }

        output[t] = v;
    }

    // A device function with a loop of its own, called from a loop of the kernel: the keys of both loops are in the call path
    [GpuDeviceFunction]
    public static int CountedShuffles(int v, int t)
    {
        for (int i = 0; i < 2; i++)
        {
            if (((t >> i) & 1) == 1)
            {
                uint mask = i == 0 ? 0xAAAAAAAAu : 0xCCCCCCCCu;
                v += Warp.ShuffleXorSync(mask, v, 2 >> i);
            }
        }

        return v;
    }

    [GpuKernel]
    public static void DeviceFunctionLoopInLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int o = 0; o < 2; o++)
        {
            v = CountedShuffles(v, t);
        }

        output[t] = v;
    }

    // Loops that run a different number of times per lane, an inner loop that restarts in every pass of the outer one, and
    // full-warp and half-warp shuffles in the same inner loop
    [GpuKernel]
    public static void InnerLoopRestartsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int o = 0; o < 2; o++)
        {
            int trips = 1 + ((t + o) & 1);
            for (int i = 0; i < trips; i++)
            {
                uint m = i == 0 ? 0xFFFFFFFFu : (o == 0 ? 0xAAAAAAAAu : 0x55555555u);
                v += Warp.ShuffleXorSync(m, v, 2) * (i + 1);
            }

            v = (v + Warp.ShuffleDownSync(0xFFFFFFFFu, v, 1)) & 0xFFFF;
        }

        output[t] = v;
    }

    // Odd lanes run a pass more before the shuffle that follows a continue (the shuffle is past the gate of the loop)
    [GpuKernel]
    public static void ShuffleAfterContinueKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int n = 0;
        int b;
        while (true)
        {
            n++;
            if ((t & 1) == 1 && n < 2)
            {
                continue;
            }

            b = Warp.ShuffleXorSync(0xFFFFFFFFu, t * 10 + n, 2);
            break;
        }

        output[t] = b;
    }

    // The condition of the loop is a warp collective: the lanes meet in the same check of it
    [GpuKernel]
    public static void CollectiveInLoopConditionKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int x = 0;
        while (Warp.AnySync(0xFFFFFFFFu, x < (t & 3)))
        {
            x++;
        }

        output[t] = x;
    }

    // A shuffle inside 16 loops that run once each
    [GpuKernel]
    public static void ShuffleInSixteenLoopsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int a0 = 0; a0 < 1; a0++)
        for (int a1 = 0; a1 < 1; a1++)
        for (int a2 = 0; a2 < 1; a2++)
        for (int a3 = 0; a3 < 1; a3++)
        for (int a4 = 0; a4 < 1; a4++)
        for (int a5 = 0; a5 < 1; a5++)
        for (int a6 = 0; a6 < 1; a6++)
        for (int a7 = 0; a7 < 1; a7++)
        for (int a8 = 0; a8 < 1; a8++)
        for (int a9 = 0; a9 < 1; a9++)
        for (int a10 = 0; a10 < 1; a10++)
        for (int a11 = 0; a11 < 1; a11++)
        for (int a12 = 0; a12 < 1; a12++)
        for (int a13 = 0; a13 < 1; a13++)
        for (int a14 = 0; a14 < 1; a14++)
        for (int a15 = 0; a15 < 1; a15++)
        {
            v += Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
        }

        output[t] = v;
    }

    // The same inside 17 loops: more than the CPU paths number, which then leave out the check of the lanes that have exited
    [GpuKernel]
    public static void ShuffleInSeventeenLoopsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int a0 = 0; a0 < 1; a0++)
        for (int a1 = 0; a1 < 1; a1++)
        for (int a2 = 0; a2 < 1; a2++)
        for (int a3 = 0; a3 < 1; a3++)
        for (int a4 = 0; a4 < 1; a4++)
        for (int a5 = 0; a5 < 1; a5++)
        for (int a6 = 0; a6 < 1; a6++)
        for (int a7 = 0; a7 < 1; a7++)
        for (int a8 = 0; a8 < 1; a8++)
        for (int a9 = 0; a9 < 1; a9++)
        for (int a10 = 0; a10 < 1; a10++)
        for (int a11 = 0; a11 < 1; a11++)
        for (int a12 = 0; a12 < 1; a12++)
        for (int a13 = 0; a13 < 1; a13++)
        for (int a14 = 0; a14 < 1; a14++)
        for (int a15 = 0; a15 < 1; a15++)
        for (int a16 = 0; a16 < 1; a16++)
        {
            v += Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
        }

        output[t] = v;
    }

    // The loop of ShuffleCountInLoopKernel written as a while loop
    [GpuKernel]
    public static void ShuffleCountInWhileKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int i = 0;
        while (i < 2)
        {
            if (((t >> i) & 1) == 1)
            {
                uint mask = i == 0 ? 0xAAAAAAAAu : 0xCCCCCCCCu;
                v += Warp.ShuffleXorSync(mask, v, 2 >> i);
            }

            i++;
        }

        output[t] = v;
    }

    // The loop of ShuffleCountInLoopKernel written as a do loop
    [GpuKernel]
    public static void ShuffleCountInDoKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int i = 0;
        do
        {
            if (((t >> i) & 1) == 1)
            {
                uint mask = i == 0 ? 0xAAAAAAAAu : 0xCCCCCCCCu;
                v += Warp.ShuffleXorSync(mask, v, 2 >> i);
            }

            i++;
        } while (i < 2);

        output[t] = v;
    }

    // Even lanes leave the loop in the first pass and odd lanes in the second: the statement that leaves cannot return to
    // the start of the loop, so all lanes meet at its shuffle. The loop has no continue
    [GpuKernel]
    public static void ShuffleInLeavingBranchKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int n = 0;
        while (true)
        {
            n++;
            if (n >= 1 + (t & 1))
            {
                v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
                break;
            }
        }

        output[t] = v;
    }

    // The same in a for loop
    [GpuKernel]
    public static void ShuffleInLeavingBranchOfForKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int k = 0; k < 3; k++)
        {
            if (k == (t & 1))
            {
                v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
                break;
            }
        }

        output[t] = v;
    }

    // The same in a do loop
    [GpuKernel]
    public static void ShuffleInLeavingBranchOfDoKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int n = 0;
        do
        {
            n++;
            if (n > (t & 1))
            {
                v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
                break;
            }
        } while (n < 5);

        output[t] = v;
    }

    [GpuDeviceFunction]
    private static int ShuffleAndReturn(int v, int pass)
    {
        for (int k = 0; k < 3; k++)
        {
            if (k == pass)
            {
                return Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
            }
        }

        return -1;
    }

    // The statement that leaves the loop is a return
    [GpuKernel]
    public static void ShuffleInReturnFromLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = ShuffleAndReturn(t, t & 1);
    }

    // The branch that leaves the loop holds a loop of its own, whose passes the lanes count together
    [GpuKernel]
    public static void LoopInLeavingBranchKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int n = 0;
        while (true)
        {
            n++;
            if (n >= 1 + (t & 1))
            {
                for (int k = 0; k < 3; k++)
                {
                    v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
                }

                break;
            }
        }

        output[t] = v;
    }

    // The branch leaves the inner loop only: the lanes meet in the same pass of the outer loop
    [GpuKernel]
    public static void LeavingBranchInOuterLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int o = 0; o < 3; o++)
        {
            int n = 0;
            while (true)
            {
                n++;
                if (n >= 1 + ((t + o) & 1))
                {
                    v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + o, 1);
                    break;
                }
            }
        }

        output[t] = v;
    }

    // The branch leaves a goto loop
    [GpuKernel]
    public static void ShuffleInLeavingBranchOfGotoKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int n = 0;
        again:
        n++;
        if (n >= 1 + (t & 1))
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
        }
        else
        {
            goto again;
        }

        output[t] = v;
    }

    // The branch leaves the loop that a goto case makes of a switch section
    [GpuKernel]
    public static void ShuffleInLeavingBranchOfGotoCaseKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int n = 0;
        switch (n)
        {
            case 0:
                n++;
                if (n >= 1 + (t & 1))
                {
                    v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
                    break;
                }

                goto case 0;
        }

        output[t] = v;
    }

    // A shuffle in every pass of a foreach
    [GpuKernel]
    public static void ShuffleInForEachKernel(int[] elements, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        foreach (int k in elements)
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        }

        output[t] = v;
    }

    // A shuffle in every pass of a goto loop
    [GpuKernel]
    public static void ShuffleInGotoLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        again:
        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        k++;
        if (k < 3)
        {
            goto again;
        }

        output[t] = v;
    }

    // ShuffleCountInLoopKernel, with a macro that writes the loop
    [GpuKernel]
    public static void ShuffleCountInUnrolledLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        Gpu.ForUnroll(0, 2, i =>
        {
            if (((t >> i) & 1) == 1)
            {
                uint mask = i == 0 ? 0xAAAAAAAAu : 0xCCCCCCCCu;
                v += Warp.ShuffleXorSync(mask, v, 2 >> i);
            }
        });

        output[t] = v;
    }

    // The odd lanes skip the first pass of the loop around the macro: their first pass of the macro is not the one that the
    // even lanes run first
    [GpuKernel]
    public static void UnrolledLoopInLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int p = 0; p < 3; p++)
        {
            uint mask = p == 0 ? 0x55555555u : 0xFFFFFFFFu;
            if (((mask >> t) & 1u) == 0u)
            {
                continue;
            }

            Gpu.ForUnroll(0, 2, k =>
            {
                v = Warp.ShuffleXorSync(mask, v * 3 + k, 2);
            });
        }

        output[t] = v;
    }

    // A label in the middle of a switch section that another section jumps to: the start of its section is not in the loop
    // that the shuffle repeats in until the last pass
    [GpuKernel]
    public static void SwitchMidLabelKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        switch (selector[0])
        {
            case 0:
                k += 10;
                goto case 1;
                mid:
                v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
                k++;
                goto case 1;
            case 1:
                if (k >= 10 && k < 13)
                {
                    goto mid;
                }

                if (k == 13)
                {
                    goto case 0;
                }

                break;
        }

        output[t] = v;
    }

    // The same, where the odd lanes skip the shuffle of the second pass
    [GpuKernel]
    public static void SwitchMidLabelSkipKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        switch (selector[0])
        {
            case 0:
                k += 10;
                goto case 1;
                mid:
                if (k != 11 || (t & 1) == 0)
                {
                    v = Warp.ShuffleXorSync(k == 11 ? 0x55555555u : 0xFFFFFFFFu, v * 3 + k, k == 11 ? 2 : 1);
                }

                k++;
                goto case 1;
            case 1:
                if (k >= 10 && k < 13)
                {
                    goto mid;
                }

                if (k == 13)
                {
                    goto case 0;
                }

                break;
        }

        output[t] = v;
    }

    // The even lanes shuffle in the first pass and the odd lanes in the second, each with the mask of all lanes
    [GpuKernel]
    public static void SwitchMidLabelDifferentPassesKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        switch (selector[0])
        {
            case 0:
                k += 10;
                goto case 1;
                mid:
                if ((t & 1) == k - 10)
                {
                    v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
                }

                k++;
                goto case 1;
            case 1:
                if (k >= 10 && k < 13)
                {
                    goto mid;
                }

                if (k == 13)
                {
                    goto case 0;
                }

                break;
        }

        output[t] = v;
    }

    // Two labels in the middle of one switch section
    [GpuKernel]
    public static void SwitchTwoLabelsKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        switch (selector[0])
        {
            case 0:
                goto case 1;
                first:
                v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
                k++;
                goto case 1;
                second:
                v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k + 5, 1);
                k++;
                goto case 1;
            case 1:
                if (k < 2)
                {
                    goto first;
                }

                if (k < 4)
                {
                    goto second;
                }

                break;
        }

        output[t] = v;
    }

    // Goto loops that overlap: the shuffle returns to restart only through next, whose own passes start again there
    [GpuKernel]
    public static void RestartGotoKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        int restarts = 0;
        restart:
        restarts++;
        next:
        k++;
        if ((k & 1) == 0)
        {
            goto restart;
        }

        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        if (k < 5)
        {
            goto next;
        }

        output[t] = v + restarts * 1000000;
    }

    // The same, where the odd lanes skip the second shuffle
    [GpuKernel]
    public static void RestartGotoSkipKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        int restarts = 0;
        restart:
        restarts++;
        next:
        k++;
        if ((k & 1) == 0)
        {
            goto restart;
        }

        if (k != 3 || (t & 1) == 0)
        {
            v = Warp.ShuffleXorSync(k == 3 ? 0x55555555u : 0xFFFFFFFFu, v * 3 + k, k == 3 ? 2 : 1);
        }

        if (k < 5)
        {
            goto next;
        }

        output[t] = v + restarts * 1000000;
    }

    // A switch section that starts with a loop and that goto case repeats: the odd lanes run the inner loop once in the
    // first pass of the section, the even lanes twice, and all of them meet again in the second pass
    [GpuKernel]
    public static void SwitchSectionStartsWithLoopKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int pass = 0;
        int i = 0;
        switch (selector[0])
        {
            case 0:
                while (i < (pass == 0 && (t & 1) == 1 ? 1 : 2))
                {
                    bool evenOnly = pass == 0 && i == 1;
                    v = Warp.ShuffleXorSync(evenOnly ? 0x55555555u : 0xFFFFFFFFu, v * 3 + i, evenOnly ? 2 : 1);
                    i++;
                }

                i = 0;
                pass++;
                if (pass < 2)
                {
                    goto case 0;
                }

                break;
        }

        output[t] = v;
    }

    // A goto loop that is entered past its label
    [GpuKernel]
    public static void GotoLoopEnteredInTheMiddleKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        if (selector[0] == 0)
        {
            goto middle;
        }

        top:
        k += 10;
        middle:
        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        k++;
        if (k < 20)
        {
            goto top;
        }

        output[t] = v;
    }

    // A goto that leaves a loop and comes back to it
    [GpuKernel]
    public static void GotoOutOfLoopAndBackKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        bool left = false;
        back:
        while (k < 3)
        {
            if (k == 1 && !left)
            {
                goto side;
            }

            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
            k++;
        }

        goto done;
        side:
        left = true;
        goto back;
        done:
        output[t] = v;
    }

    // Two labels with an empty block between them name one place: the lanes of a pass go back through different ones
    [GpuKernel]
    public static void LabelsAroundEmptyBlockKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        first:
        {
        }

        ;
        second:
        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        k++;
        if (k < 4)
        {
            if (((t + k) & 1) == 0)
            {
                goto first;
            }

            goto second;
        }

        output[t] = v;
    }

    // The same, where the second label is the first statement of a block after the first label
    [GpuKernel]
    public static void LabelInBlockKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        first:
        {
            second:
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
            k++;
            if (k < 4)
            {
                if (((t + k) & 1) == 0)
                {
                    goto first;
                }

                goto second;
            }
        }

        output[t] = v;
    }

    // The loop is entered at its second label, so a pass starts there whichever label a lane goes back to
    [GpuKernel]
    public static void LanesReturnBeforeTheEntryKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        goto entry;
        before:
        v++;
        entry:
        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        k++;
        if (k < 4)
        {
            if (((t + k) & 1) == 0)
            {
                goto before;
            }

            goto entry;
        }

        output[t] = v;
    }

    // The even lanes go back to the start of the outer loop, the odd lanes only to the start of the inner one: every lane has
    // jumped back once when it reaches the second shuffle
    [GpuKernel]
    public static void LanesReturnToDifferentLoopsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        restart:
        v++;
        next:
        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        k++;
        if (k < 2)
        {
            if ((t & 1) == 0)
            {
                goto restart;
            }

            goto next;
        }

        output[t] = v;
    }

    // The same in a loop whose first pass only half of the lanes run: they have jumped back more often than the others when
    // all lanes meet in the second pass
    [GpuKernel]
    public static void LanesReturnToDifferentLoopsInLoopKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        for (int i = 0; i < 2; i++)
        {
            if (i == 0 && (t & 2) != 0)
            {
                continue;
            }

            uint mask = i == 0 ? 0x33333333u : 0xFFFFFFFFu;
            int k = 0;
            restart:
            v++;
            next:
            v = Warp.ShuffleXorSync(mask, v * 3 + k, 1);
            k++;
            if (k < 3)
            {
                if ((t & 1) == 0)
                {
                    goto restart;
                }

                goto next;
            }
        }

        output[t] = v;
    }

    // A goto loop directly in another, where the odd lanes run the inner one once more: they have jumped back more often than
    // the others when all lanes meet in the same pass of the outer one
    [GpuKernel]
    public static void GotoInnerLoopUnevenKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int o = 0;
        int i;
        outer:
        i = 0;
        inner:
        v = Warp.ShuffleXorSync(i == 0 ? 0xFFFFFFFFu : 0xAAAAAAAAu, v * 3 + i, i == 0 ? 1 : 2);
        i++;
        if (i < 1 + (t & 1))
        {
            goto inner;
        }

        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + o, 1);
        o++;
        if (o < 3)
        {
            goto outer;
        }

        output[t] = v;
    }

    // Three goto loops, one directly in another; the innermost runs one to four times
    [GpuKernel]
    public static void GotoThreeLevelsUnevenKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int a = 0;
        int b;
        int c;
        first:
        b = 0;
        second:
        c = 0;
        third:
        v = Warp.ShuffleXorSync(1u << t, v * 3 + c, 0);
        c++;
        if (c < 1 + (t & 3))
        {
            goto third;
        }

        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + b, 1);
        b++;
        if (b < 2)
        {
            goto second;
        }

        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + a, 2);
        a++;
        if (a < 3)
        {
            goto first;
        }

        output[t] = v;
    }

    // Two goto loops one after the other in a goto case loop; the first is uneven
    [GpuKernel]
    public static void GotoSiblingsInGotoCaseKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int o = 0;
        int i;
        switch (selector[0])
        {
            case 0:
                i = 0;
                one:
                v = Warp.ShuffleXorSync(1u << t, v * 3 + i, 0);
                i++;
                if (i < 1 + (t & 1))
                {
                    goto one;
                }

                i = 0;
                two:
                v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + i, 1);
                i++;
                if (i < 2)
                {
                    goto two;
                }

                o++;
                if (o < 3)
                {
                    goto case 0;
                }

                break;
        }

        output[t] = v;
    }

    // Each lane retries on its own, then all lanes vote on another round
    [GpuKernel]
    public static void GotoRetryUntilVoteKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int tries;
        retry:
        tries = 0;
        probe:
        v += Warp.ReduceAddSync(1u << t, 1);
        tries++;
        if (tries < (t & 3))
        {
            goto probe;
        }

        if (Warp.AnySync(0xFFFFFFFFu, v < 40))
        {
            goto retry;
        }

        output[t] = v;
    }

    // The label is directly in front of the loop: in every pass half of the lanes go back by the goto and half by the loop
    [GpuKernel]
    public static void LanesReturnByLabelOfWhileKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        top:
        while (k < 4)
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
            k++;
            if (((t + k) & 1) == 0)
            {
                goto top;
            }

            v++;
        }

        output[t] = v;
    }

    // The same with a do loop behind the start of a switch section and two labels
    [GpuKernel]
    public static void LanesReturnByLabelOfDoKernel(int[] selector, int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        switch (selector[0])
        {
            case 0:
                first:
                second:
                do
                {
                    v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
                    k++;
                    if (((t + k) & 1) == 0 && k < 4)
                    {
                        if ((t & 2) == 0)
                        {
                            goto first;
                        }

                        if ((t & 4) == 0)
                        {
                            goto second;
                        }

                        goto case 0;
                    }

                    v++;
                }
                while (k < 4);

                break;
        }

        output[t] = v;
    }

    // The even lanes shuffle in the first pass of the outer goto loop and the odd lanes in the second
    [GpuKernel]
    public static void GotoOuterDifferentPassesKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int o = 0;
        int i;
        outer:
        i = 0;
        inner:
        v = Warp.ShuffleXorSync(1u << t, v + i, 0);
        i++;
        if (i < 2)
        {
            goto inner;
        }

        if ((t & 1) == o)
        {
            v = Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
        }

        o++;
        if (o < 2)
        {
            goto outer;
        }

        output[t] = v;
    }

    // The odd lanes enter the loop past its label, so the lanes meet in different passes
    [GpuKernel]
    public static void LanesEnterLoopAtDifferentPointsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = t;
        int k = 0;
        if ((t & 1) == 1)
        {
            goto middle;
        }

        top:
        v += 10;
        middle:
        v = Warp.ShuffleXorSync(0xFFFFFFFFu, v * 3 + k, 1);
        k++;
        if (k < 3)
        {
            goto top;
        }

        output[t] = v;
    }

    // Undefined: two lanes reach one call in the same pass with different masks. The mask of lane 1 holds only lane 1, so it
    // goes on alone and exits; lane 0 waits for lane 1 until then, and is reported
    [GpuKernel]
    public static void DifferentMasksKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            if (t < 2)
            {
                v += Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
            }
        }

        output[t] = v;
    }

    // Lane 5 leaves before the first grid sync; the others reduce again in the same rounds of the later grid phases
    [GpuKernel(Cooperative = true)]
    public static void LaneExitsBeforeGridSyncKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 3; i++)
        {
            v += Warp.ReduceAddSync(0xFFFFFFFFu, 1);
            if (t == 5)
            {
                break;
            }

            Gpu.SyncGrid();
        }

        output[BlockIndex.X * 32 + t] = v;
    }

    // Lane 1 calls in the first pass with a mask of its own and leaves; lane 0 names both lanes in the second pass and goes on
    // once lane 1 has exited
    [GpuKernel]
    public static void LaneOfTheMaskLeavesInAnEarlierPassKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            if (t == 1 - i)
            {
                v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
                if (t == 1)
                {
                    break;
                }
            }
        }

        output[t] = v;
    }

    // Undefined: lanes 0 and 1 call once with different overlapping masks. The lane that names both waits until the other
    // has exited. lateLane takes two rounds more to reach the call (-1: neither does)
    [GpuKernel]
    public static void ExitedLanePassedAnotherMaskKernel(int[] output, int wideLane, int lateLane)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t < 2)
        {
            if (t == lateLane)
            {
                Gpu.SyncWarp(1u << t);
                Gpu.SyncWarp(1u << t);
            }

            v = Warp.ReduceAddSync(t == wideLane ? 3u : 1u << t, t + 1);
        }

        output[t] = v;
    }

    // Undefined: the same at the other kinds of collectives. The shuffle reads its own lane, so the lane that exited is only
    // in its mask
    [GpuKernel]
    public static void ExitedLanePassedAnotherMaskAtOtherCollectivesKernel(int[] output, int kind)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t < 2)
        {
            uint mask = t == 0 ? 3u : 2u;
            if (kind == 0)
            {
                v = Warp.ShuffleXorSync(mask, t + 1, 0);
            }
            else if (kind == 1)
            {
                v = Warp.AllSync(mask, t < 2) ? 1 : 0;
            }
            else if (kind == 2)
            {
                v = (int)Gpu.MatchAnySync(mask, 7);
            }
            else
            {
                Gpu.SyncWarp(mask);
            }
        }

        output[t] = v;
    }

    // Undefined: lanes 0 and 1 pass different masks in the first pass and lane 1 exits. The calls of Warp.ActiveMask() around
    // the reduction, which no mask belongs to, do not hide it
    [GpuKernel]
    public static void ExitedLanePassedAnotherMaskBetweenActiveMasksKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t < 2)
        {
            for (int i = 0; i < 2; i++)
            {
                v += (int)Warp.ActiveMask();
                v += Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
                v += (int)Warp.ActiveMask();
                if (t == 1)
                {
                    return;
                }
            }
        }

        output[t] = v;
    }

    // Undefined: lanes 0 and 1 of the block errorBlock pass different masks and lane 1 exits; the other blocks pass the same
    // mask. The calls of a block are not mistaken for those of the block before it
    [GpuKernel]
    public static void ExitedLanePassedAnotherMaskInALaterBlockKernel(int[] output, int errorBlock)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t < 2)
        {
            v = Warp.ReduceAddSync(t == 0 || BlockIndex.X != errorBlock ? 3u : 2u, t + 1);
        }

        output[t] = v;
    }

    // Undefined: lanes 0 and 1 pass different masks inside 16 loops that run once each, and lane 1 exits. The CPU paths
    // number the passes of all 16 loops
    [GpuKernel]
    public static void ExitedLanePassedAnotherMaskInSixteenLoopsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t < 2)
        {
            for (int a0 = 0; a0 < 1; a0++)
            for (int a1 = 0; a1 < 1; a1++)
            for (int a2 = 0; a2 < 1; a2++)
            for (int a3 = 0; a3 < 1; a3++)
            for (int a4 = 0; a4 < 1; a4++)
            for (int a5 = 0; a5 < 1; a5++)
            for (int a6 = 0; a6 < 1; a6++)
            for (int a7 = 0; a7 < 1; a7++)
            for (int a8 = 0; a8 < 1; a8++)
            for (int a9 = 0; a9 < 1; a9++)
            for (int a10 = 0; a10 < 1; a10++)
            for (int a11 = 0; a11 < 1; a11++)
            for (int a12 = 0; a12 < 1; a12++)
            for (int a13 = 0; a13 < 1; a13++)
            for (int a14 = 0; a14 < 1; a14++)
            for (int a15 = 0; a15 < 1; a15++)
            {
                v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
            }
        }

        output[t] = v;
    }

    // The same inside 17 loops, whose passes the CPU paths do not number: they leave out the check, and lane 0 goes on
    // without lane 1
    [GpuKernel]
    public static void LanesPassMasksInSeventeenLoopsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t < 2)
        {
            for (int a0 = 0; a0 < 1; a0++)
            for (int a1 = 0; a1 < 1; a1++)
            for (int a2 = 0; a2 < 1; a2++)
            for (int a3 = 0; a3 < 1; a3++)
            for (int a4 = 0; a4 < 1; a4++)
            for (int a5 = 0; a5 < 1; a5++)
            for (int a6 = 0; a6 < 1; a6++)
            for (int a7 = 0; a7 < 1; a7++)
            for (int a8 = 0; a8 < 1; a8++)
            for (int a9 = 0; a9 < 1; a9++)
            for (int a10 = 0; a10 < 1; a10++)
            for (int a11 = 0; a11 < 1; a11++)
            for (int a12 = 0; a12 < 1; a12++)
            for (int a13 = 0; a13 < 1; a13++)
            for (int a14 = 0; a14 < 1; a14++)
            for (int a15 = 0; a15 < 1; a15++)
            for (int a16 = 0; a16 < 1; a16++)
            {
                v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
            }
        }

        output[t] = v;
    }

    // Correct: lane 1 exits after the first pass, and the others go on with the mask of the lanes that are left
    [GpuKernel]
    public static void LaneExitsBetweenActiveMasksKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 3; i++)
        {
            v = v * 100 + Warp.ReduceAddSync(Warp.ActiveMask(), 1);
            if (t == 1)
            {
                break;
            }
        }

        output[t] = v;
    }

    // Undefined: lane 31 passes the mask 0, reads no lane, as its source is outside the width, and exits. Lane 0 names it
    [GpuKernel]
    public static void ExitedLanePassedNoLanesKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t == 0 || t == 31)
        {
            v = Warp.ShuffleDownSync(t == 0 ? 0x80000001u : 0u, t + 1, t == 0 ? 0u : 1u);
        }

        output[t] = v;
    }

    // LaneOfTheMaskLeavesInAnEarlierPassKernel with a grid sync between the passes: lane 1 exits before it
    [GpuKernel(Cooperative = true)]
    public static void ExitedLanePassedAnotherMaskBeforeGridSyncKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            if (t == 1 - i)
            {
                v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
            }

            if (t == 1)
            {
                break;
            }

            Gpu.SyncGrid();
        }

        output[BlockIndex.X * 32 + t] = v;
    }

    // Correct: lane 1 is in the mask and exits without reaching the call
    [GpuKernel]
    public static void LaneOfTheMaskExitsWithoutTheCallKernel(int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 1)
        {
            return;
        }

        output[t] = Warp.ReduceAddSync(0xFFFFFFFFu, 1);
    }

    // Correct, the example of the CUDA Programming Guide: the lanes 0 to 3 vote, lane 0 exits, the others vote at another call
    // with the full mask
    [GpuKernel]
    public static void LaneExitsBetweenTwoVotesKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        if (t < 4)
        {
            v = Warp.AllSync(0b1111u, t < 4) ? 1 : 0;
        }

        output[t] = v;
        if (t == 0)
        {
            return;
        }

        output[t] = v + (Warp.AllSync(0xFFFFFFFFu, t > 0) ? 2 : 0);
    }

    // Lane 0 waits with a mask that holds lane 1. Lane 1 passes the call alone first and brings that mask in its second pass
    [GpuKernel]
    public static void LaneBringsTheMaskInALaterPassKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            if (t == 1 || (t == 0 && i == 0))
            {
                v += Warp.ReduceAddSync(t == 1 && i == 0 ? 2u : 3u, t + 1);
            }
        }

        output[t] = v;
    }

    // Correct: the halves of the warp meet at one call with disjoint masks, the lower half exits, and the upper half calls
    // it again with the full mask
    [GpuKernel]
    public static void HalfExitsAfterDisjointMasksKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            uint half = t < 16 ? 0x0000FFFFu : 0xFFFF0000u;
            v += Warp.ReduceAddSync(i == 0 ? half : 0xFFFFFFFFu, 1);
            if (t < 16)
            {
                break;
            }
        }

        output[t] = v;
    }

    // Correct: in one warp of the grid lane 1 calls alone and lane 0 does not, in every other warp lane 0 calls with both
    // lanes in its mask and lane 1 exits without the call. What lane 1 of that one warp passed says nothing about the others
    [GpuKernel]
    public static void OneWarpPassesAnotherMaskKernel(int[] output, int otherWarp)
    {
        int t = ThreadIndex.X;
        int lane = t & 31;
        int warp = BlockIndex.X * 2 + (t >> 5);
        int v = 0;
        if (lane < 2 && (lane == 1) == (warp == otherWarp))
        {
            v = Warp.ReduceAddSync(lane == 0 ? 3u : 2u, lane + 1);
        }

        output[BlockIndex.X * 64 + t] = v;
    }

    // LaneOfTheMaskLeavesInAnEarlierPassKernel in a loop of a goto
    [GpuKernel]
    public static void LaneLeavesInAnEarlierGotoPassKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        int i = 0;
    Again:
        if (t == 1 - i)
        {
            v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
            if (t == 1)
            {
                goto Done;
            }
        }

        i++;
        if (i < 2)
        {
            goto Again;
        }

    Done:
        output[t] = v;
    }

    // The same in a loop of a goto case; start is 0
    [GpuKernel]
    public static void LaneLeavesInAnEarlierGotoCasePassKernel(int[] output, int start)
    {
        int t = ThreadIndex.X;
        int v = 0;
        int i = 0;
        switch (start)
        {
            case 0:
                if (t == 1 - i)
                {
                    v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
                }

                i++;
                if (i < 2 && t != 1)
                {
                    goto case 0;
                }

                break;
            default:
                v = -1;
                break;
        }

        output[t] = v;
    }

    [GpuDeviceFunction]
    private static int ReduceOnce(uint mask, int value) => Warp.ReduceAddSync(mask, value);

    // The same with the collective in a device function: only the loop of the caller tells the passes apart
    [GpuKernel]
    public static void LaneLeavesInAnEarlierPassOfTheCallerKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            if (t == 1 - i)
            {
                v = ReduceOnce(t == 0 ? 3u : 2u, t + 1);
            }

            if (t == 1)
            {
                break;
            }
        }

        output[t] = v;
    }

    // The same in the first pass of an inner loop: only the outer loop tells the passes apart
    [GpuKernel]
    public static void LaneLeavesInAnEarlierOuterPassKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                if (t == 1 - i && j == 0)
                {
                    v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
                }
            }

            if (t == 1)
            {
                break;
            }
        }

        output[t] = v;
    }

    // Undefined: lanes 0 and 1 call in the same pass of both loops with different masks. In the first outer pass lane 1 runs the
    // inner loop once and lane 0 does not, so the passes of the inner loop agree only when they start again
    [GpuKernel]
    public static void InnerPassesDifferBeforeAnotherMaskKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < (i == 0 ? t & 1 : 1); j++)
            {
                if (i == 1 && t < 2)
                {
                    v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
                }
            }
        }

        output[t] = v;
    }

    // Undefined: the same in a loop of a goto, which both lanes run twice
    [GpuKernel]
    public static void AnotherMaskInTheSameGotoPassKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int v = 0;
        int i = 0;
    Again:
        if (i == 1 && t < 2)
        {
            v = Warp.ReduceAddSync(t == 0 ? 3u : 2u, t + 1);
        }

        i++;
        if (i < 2)
        {
            goto Again;
        }

        output[t] = v;
    }
}
