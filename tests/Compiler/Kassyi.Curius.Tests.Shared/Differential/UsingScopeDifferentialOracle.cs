#nullable enable
// ReSharper disable All
namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The bodies of <see cref="UsingScopeDifferentialKernels"/> as plain C#, without the barriers and the mask reads,
/// which change no value of a single lane.
/// </summary>
internal static class UsingScopeDifferentialOracle
{
    public static void SuspendingInitializer(int t, long[] log, int[] ones)
    {
        using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
        log[t] = (log[t] * 10) + 5;
    }

    public static void LoopThenBarrier(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void LoopWithIncrementor(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++, log[t] = (log[t] * 10) + 7)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void NestedLoops(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                log[t] = (log[t] * 10) + 5;
            }

            log[t] = (log[t] * 10) + 9;
        }
    }

    public static void WhileLoop(int t, long[] log, int[] ones)
    {
        int i = 0;
        while (i < 2)
        {
            i++;
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void DoLoop(int t, long[] log, int[] ones)
    {
        int i = 0;
        do
        {
            i++;
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }
        while (i < 2);

        log[t] = (log[t] * 10) + 9;
    }

    public static void ForEachLoop(int t, long[] log, int[] ones)
    {
        foreach (int one in ones)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 4 + one;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void IfElseBranches(int t, long[] log, int[] ones)
    {
        if (ones[0] == 1)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }
        else
        {
            log[t] = (log[t] * 10) + 6;
        }

        if (ones[1] == 0)
        {
            log[t] = (log[t] * 10) + 7;
        }
        else
        {
            using var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            log[t] = (log[t] * 10) + 8;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SwitchSection(int t, long[] log, int[] ones)
    {
        switch (ones[0])
        {
            case 1:
            {
                using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                log[t] = (log[t] * 10) + 5;
                break;
            }
            default:
                log[t] = (log[t] * 10) + 7;
                break;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SwitchSectionNestedBlock(int t, long[] log, int[] ones)
    {
        switch (ones[0])
        {
            case 1:
                {
                    using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                    log[t] = (log[t] * 10) + 5;
                }

                log[t] = (log[t] * 10) + 7;
                break;
            default:
                break;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SwitchSectionLabeledBlock(int t, long[] log, int[] ones)
    {
        int i = 0;
        switch (ones[0])
        {
            case 1:
                Again:
                {
                    using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                    i++;
                    log[t] = (log[t] * 10) + 5;
                }

                if (i < 2)
                {
                    goto Again;
                }

                log[t] = (log[t] * 10) + 7;
                break;
            default:
                break;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void TwoDeclarations(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            using var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void TwoDeclarators(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void DeclaratorReadsEarlierOne(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            log[t] = (log[t] * 10) + Four();
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = a.Id + 1 };
            int Four() => 4;
            int Next() => b.Id + 3;
            log[t] = (log[t] * 10) + Next();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionReadsEarlierDeclarator(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = Next() };
            int Next() => Current() + 1;
            int Current() => a.Id;
            log[t] = (log[t] * 10) + b.Id + Current();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionReadsEarlierDeclaratorWithoutBarrierInBlock(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = Next() };
            int Next() => a.Id + 1;
            log[t] = (log[t] * 10) + b.Id + Next();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void LaterDeclaratorSplits(int t, long[] log, int[] ones)
    {
        log[t] = (log[t] * 10) + 6;
        using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
            b = new UsingScopeRecorder { Log = log, Slot = t, Id = 3 };
        log[t] = (log[t] * 10) + b.Id;
    }

    public static void UnreachedCallToDiscard(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            goto Next;
#pragma warning disable CS0162 // The call that the goto jumps over is the form under test
            _ = Get();
#pragma warning restore CS0162
            Next:
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            int Get() => a.Id + 3;
            log[t] = (log[t] * 10) + 1;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionInInitializer(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = Three() };
            log[t] = (log[t] * 10) + 5;
            int Three() => 3;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void RecursiveFunctionsOfEarlierCall(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Append(1);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
            void Append(int count)
            {
                log[t] = (log[t] * 10) + count;
                if (count > 0)
                {
                    Six(count - 1);
                }
            }

            void Six(int count)
            {
                log[t] = (log[t] * 10) + 6;
                if (count > 0)
                {
                    Append(count - 1);
                }
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void CheckedBlock(int t, long[] log, int[] ones)
    {
        checked
        {
            Two();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
            void Two()
            {
                log[t] = (log[t] * 10) + 2;
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void BranchInScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (t % 4 < 2)
            {
                log[t] = (log[t] * 10) + 4;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void LabeledDeclaration(int t, long[] log, int[] ones)
    {
        int i = 0;
        Again:
        {
            i++;
            if (i > 100)
            {
                goto Declare;
            }

            log[t] = (log[t] * 10) + 6;
            Declare:
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        if (i < 2)
        {
            goto Again;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void LocalFunctionsAfterDeclaration(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            log[t] = AddDigit(log[t]);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            const int Digit = 6;
            int five = 5;
            long AddDigit(long value) => Shift(value) + Digit;
            long Shift(long value) => value * 10;
            long AddFive(long value) => Shift(value) + five;
            log[t] = AddFive(log[t]);
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedLocalsOfEarlierCall(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            int kept = Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = UsingScopeCalls.Pick(1, out var picked) };
            int later;
            _ = UsingScopeCalls.Pick(2, out var inner);
            int digit = 3;
            int Keep(int value)
            {
                picked = value;
                inner = value;
                digit = value;
                later = value - 3;
                return picked - 1;
            }

            log[t] = (log[t] * 10) + kept;
            log[t] = (log[t] * 10) + picked;
            log[t] = (log[t] * 10) + inner;
            log[t] = (log[t] * 10) + digit;
            log[t] = (log[t] * 10) + later;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void StackArrayOfUnreachedCall(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
#pragma warning disable CS0162 // The call in a branch that never runs is the form under test
            if (false)
            {
                log[t] = Get();
            }
#pragma warning restore CS0162

            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            var digits = new int[] { 1, 2 };
            int Get() => digits[1] + 3;
            log[t] = (log[t] * 10) + Get();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void UnreachedCallInOwnInitializer(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = false ? Get() : 1 };
            int Get() => a.Id + 3;
            log[t] = (log[t] * 10) + Get();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void UnreachedCallInLaterDeclarator(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = false ? Get() : a.Id + 1 };
            int Get() => b.Id + 3;
            log[t] = (log[t] * 10) + Get();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void UnreachedCallsOfLabeledFunction(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
#pragma warning disable CS0162 // The calls in a branch and a loop that never run are the form under test
            if (false)
            {
                log[t] = Get();
            }

            while (false)
                Show();
#pragma warning restore CS0162

            bool never = false && Get() == 1;
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int two = 2;
            if (ones[0] == 0)
            {
                goto Declare;
            }

            log[t] = (log[t] * 10) + 6;
            Declare:
            int Get() => a.Id + two;
            void Show() => log[t] = (log[t] * 10) + Get() + 1;
            log[t] = (log[t] * 10) + (never ? 7 : Get());
            Show();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void UnreachedCallWithoutBarrierInBlock(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = false ? Get() : 1 };
            int Get() => a.Id + 3;
            log[t] = (log[t] * 10) + Get();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedLocalsWithoutBarrierInBlock(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            int kept = Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = UsingScopeCalls.Pick(1, out var picked) };
            int later;
            _ = UsingScopeCalls.Pick(2, out var inner);
            int digit = 3;
            int Keep(int value)
            {
                picked = value;
                inner = value;
                digit = value;
                later = value - 3;
                return picked - 1;
            }

            log[t] = (log[t] * 10) + kept;
            log[t] = (log[t] * 10) + picked;
            log[t] = (log[t] * 10) + inner;
            log[t] = (log[t] * 10) + digit;
            log[t] = (log[t] * 10) + later;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedConditionalOutVarOfEarlierCall(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            int kept = Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (ones[0] == 1 && UsingScopeCalls.Pick(5, out var picked) == 5)
            {
                log[t] = (log[t] * 10) + picked;
            }

            int Keep(int value)
            {
                picked = value;
                return picked - 1;
            }

            log[t] = (log[t] * 10) + kept;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedLocalsAcrossTwoDeclarations(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            int kept = Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int digit = 3;
            using var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            int other = digit + 1;
            int Keep(int value)
            {
                digit = value;
                other = value;
                return digit - 1;
            }

            log[t] = (log[t] * 10) + kept;
            log[t] = (log[t] * 10) + digit;
            log[t] = (log[t] * 10) + other;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedLocalOfIndirectCall(int t, long[] log, int[] ones)
    {
        First();
        Show();
        void First() => Keep();
        using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
        int kept;
        void Keep() => kept = 7;
        void Show() => log[t] = (log[t] * 10) + kept;
        kept = 3;
        log[t] = (log[t] * 10) + kept;
    }

    public static void LocalOfIndirectCallOnly(int t, long[] log, int[] ones)
    {
        First();
        void First() => Keep();
        using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
        int kept;
        void Keep() => kept = 7;
        kept = 3;
        log[t] = (log[t] * 10) + kept;
    }

    public static void SharedLocalOfIndirectCallInLoop(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            First();
            Show();
            void First() => Keep();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept;
            void Keep() => kept = 7;
            void Show() => log[t] = (log[t] * 10) + kept;
            kept = 3;
            log[t] = (log[t] * 10) + kept;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedPatternVariable(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (i is int picked && picked == 1)
            {
                log[t] = (log[t] * 10) + 4;
            }

            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + picked;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedPatternVariableWithoutSplitAfter(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (i is int picked && picked == 1)
            {
                log[t] = (log[t] * 10) + 4;
            }

            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + picked;
        }
    }

    public static void SharedNullablePatternVariable(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            int? maybe = i == 0 ? null : 5;
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (maybe is int picked)
            {
                log[t] = (log[t] * 10) + 4;
            }

            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + picked;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedNotPatternVariable(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            int? maybe = i == 0 ? null : 5;
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (maybe is not int picked)
            {
                log[t] = (log[t] * 10) + 4;
            }

            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + picked;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedDeconstructionVariable(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 4;
            var (picked, (other, _)) = (3, (6, 5));
            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + picked;
            log[t] = (log[t] * 10) + other;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionNamedLikeLocalOfEarlierCall(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Keep(3);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept;
            void Keep(int value)
            {
                int sum = value + 1;
                kept = sum;
            }

            int sum() => a.Id + kept;
            log[t] = (log[t] * 10) + kept;
            log[t] = (log[t] * 10) + sum();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionNamedLikeLocalWithoutBarrierInBlock(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Keep(3);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept;
            void Keep(int value)
            {
                int sum = value + 1;
                kept = sum;
            }

            int sum() => a.Id + kept;
            log[t] = (log[t] * 10) + kept;
            log[t] = (log[t] * 10) + sum();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionNamedLikeNestedFunctionOfEarlierCall(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Keep(3);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept;
            void Keep(int value)
            {
                int Next() => value + 1;
                kept = Next();
            }

            int Next() => a.Id + kept;
            log[t] = (log[t] * 10) + kept;
            log[t] = (log[t] * 10) + Next();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionNamedLikeParameterOfEarlierCall(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            log[t] = (log[t] * 10) + Next(2);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept = 2;
            static int Next(int other) => other + 1;
            int other() => a.Id + kept;
            log[t] = (log[t] * 10) + other();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void FunctionNamedLikeTypeUsedEarlier(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            UsingScopePair pair = default;
            pair.Left = 4;
            log[t] = (log[t] * 10) + pair.Left;
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept = 2;
            int UsingScopePair() => a.Id + kept;
            log[t] = (log[t] * 10) + UsingScopePair();
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedMixedDeconstruction(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 4;
            (int first, var (picked, _)) = (1, (2, 3));
            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + first;
            log[t] = (log[t] * 10) + picked;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedLabeledLocal(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            int kept = Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (ones[0] == 0)
            {
                goto Declare;
            }

            log[t] = (log[t] * 10) + 4;
            Declare:
            int picked = 3, next = picked + 1;
            int Keep(int value)
            {
                picked = value;
                return picked - 1;
            }

            log[t] = (log[t] * 10) + kept;
            log[t] = (log[t] * 10) + next;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void SharedLocalBetweenDeclarators(int t, long[] log, int[] ones)
    {
        int calls = 0;
        for (int i = 0; i < 2; i++)
        {
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int first = Next(), picked = Next(), last = Next(), copy = picked;
            void Keep(int value) => picked = value;
            int Next()
            {
                calls++;
                return calls;
            }

            log[t] = (log[t] * 10) + first;
            log[t] = (log[t] * 10) + picked;
            log[t] = (log[t] * 10) + last;
            log[t] = (log[t] * 10) + copy;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void LabeledConstantOfEarlierCall(int t, long[] log, int[] ones)
    {
        log[t] = AddDigit(log[t]);
        using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
        if (ones[0] == 0)
        {
            goto Declare;
        }

        log[t] = (log[t] * 10) + 4;
        Declare:
        const int Digit = 6;
        long AddDigit(long value) => (value * 10) + Digit;
        log[t] = (log[t] * 10) + Digit;
    }

    public static void FunctionBeforeDeclarationCalledAfter(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            void First() => Show();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int five = 5;
            First();
            void Show() => log[t] = (log[t] * 10) + five;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void RefStructResource(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRefRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ContinueBeforeDeclaration(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            if ((t + i) % 2 == 0)
            {
                continue;
            }

            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ContinueInScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if ((t + i) % 2 == 0)
            {
                continue;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ContinueInTwoScopes(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
            {
                using (var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 })
                {
                    if ((t + i) % 2 == 0)
                    {
                        continue;
                    }

                    log[t] = (log[t] * 10) + 5;
                }

                log[t] = (log[t] * 10) + 4;
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static unsafe void ContinueInFixed(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            fixed (long* p = &log[t])
            {
                if ((t + i) % 2 == 0)
                {
                    continue;
                }

                p[0] = (p[0] * 10) + 5;
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ContinueInSwitchInScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
            {
                switch ((t + i) % 3)
                {
                    case 0:
                        continue;
                    case 1:
                        log[t] = (log[t] * 10) + 3;
                        break;
                    default:
                        log[t] = (log[t] * 10) + 7;
                        break;
                }

                log[t] = (log[t] * 10) + 5;
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void BreakInScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (t % 2 == 0)
            {
                break;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ReturnInScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (t % 2 == 0)
            {
                return;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ForwardGotoInScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                if (t % 2 == 0)
                {
                    goto Next;
                }

                log[t] = (log[t] * 10) + 5;
            }

            Next:
            log[t] = (log[t] * 10) + 9;
        }
    }

    public static void BackwardGotoInScope(int t, long[] log, int[] ones)
    {
        int n = 0;
        Again:
        using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
        {
            n++;
            if (t % 2 == 0 && n < 2)
            {
                goto Again;
            }

            log[t] = (log[t] * 10) + 3;
            if (t % 3 == 0 && n < 3)
            {
                goto Again;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ForwardGotoWithinScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
            {
                if ((t + i) % 2 == 0)
                {
                    goto Skip;
                }

                log[t] = (log[t] * 10) + 5;
                Skip:
                log[t] = (log[t] * 10) + 4;
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ScopeThatAlwaysJumps(int t, long[] log, int[] ones)
    {
        int n = 0;
        Again:
        using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
        {
            n++;
            if (n < 2 + (t % 2))
            {
                goto Again;
            }

            goto Done;
        }

        Done:
        log[t] = (log[t] * 10) + 9;
    }

    public static void BreakOutOfSwitchInScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            switch (t % 3)
            {
                case 0:
                    using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
                    {
                        if (i == 0)
                        {
                            break;
                        }

                        log[t] = (log[t] * 10) + 5;
                    }

                    break;
                default:
                    log[t] = (log[t] * 10) + 7;
                    break;
            }

        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void BackwardGotoInTwoScopes(int t, long[] log, int[] ones)
    {
        int n = 0;
        Again:
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            using var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            n++;
            if (t % 2 == 0 && n < 2)
            {
                goto Again;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void BreakAtScopeEnd(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 4; i++)
        {
            if (i < t % 2)
            {
                continue;
            }

            using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
            {
                log[t] = (log[t] * 10) + 5;
                break;
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ForwardGotoWithinLastScope(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 4; i++)
        {
            if (i < t % 2)
            {
                continue;
            }

            using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
            {
                if (t % 4 == 0)
                {
                    goto Skip;
                }

                log[t] = (log[t] * 10) + 5;
                Skip:
                log[t] = (log[t] * 10) + 4;
                break;
            }
        }

        log[t] = (log[t] * 10) + 9;
    }

    public static void ForwardGotoWithinScopeOutOfGotoLoop(int t, long[] log, int[] ones)
    {
        int n = 0;
        Again:
        n++;
        if (n > t % 2)
        {
            using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
            {
                if (t % 4 == 0)
                {
                    goto Skip;
                }

                log[t] = (log[t] * 10) + 5;
                Skip:
                log[t] = (log[t] * 10) + 4;
            }

            goto Done;
        }

        log[t] = (log[t] * 10) + 3;
        goto Again;
        Done:
        log[t] = (log[t] * 10) + 9;
    }
}
