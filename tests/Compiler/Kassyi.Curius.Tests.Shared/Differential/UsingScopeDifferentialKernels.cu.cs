#nullable enable
// ReSharper disable All
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Appends its digit to the log of its lane when it is disposed.</summary>
public struct UsingScopeRecorder : IDisposable
{
    public long[] Log;
    public int Slot;
    public int Id;

    public void Dispose()
    {
        Log[Slot] = (Log[Slot] * 10) + Id;
    }
}

/// <summary>A recorder that a device function can return: it holds no array.</summary>
public unsafe struct UsingScopePointerRecorder : IDisposable
{
    public long* Log;
    public int Id;

    public void Dispose()
    {
        Log[0] = (Log[0] * 10) + Id;
    }
}

/// <summary>A <see cref="UsingScopeRecorder"/> that is a ref struct.</summary>
public ref struct UsingScopeRefRecorder
{
    public long[] Log;
    public int Slot;
    public int Id;

    public void Dispose()
    {
        Log[Slot] = (Log[Slot] * 10) + Id;
    }
}

/// <summary>A type whose name a local function may share.</summary>
public struct UsingScopePair
{
    public int Left;
    public int Right;
}

/// <summary>The device functions that the kernels and their oracle both call.</summary>
public static class UsingScopeCalls
{
    [GpuDeviceFunction]
    public static int Pick(int value, out int picked)
    {
        picked = value;
        return value;
    }
}

/// <summary>
/// A <c>using</c> or <c>fixed</c> scope that ends before a split point follows, or that a jump leaves in a method that
/// reads <c>Warp.ActiveMask()</c>. Every lane writes digits in the order things happen, so a lost, repeated or
/// misplaced <c>Dispose</c> changes the number. <see cref="UsingScopeDifferentialOracle"/> holds the same bodies as
/// plain C#.
/// </summary>
/// <remarks><c>ones</c> holds two ones that the compiler does not know. <c>meet</c> counts the reads of a mask that is
/// not full, at places where every lane of the warp arrives, and adds <see cref="OwnLaneMissing"/> for a mask without
/// the lane that reads it.</remarks>
[SkipSnapshotConsistency("Verified by UsingScopeDifferentialTests on every path, against the same bodies in plain C#")]
public static partial class UsingScopeDifferentialKernels
{
    public const int OwnLaneMissing = 1000;

    [GpuDeviceFunction]
    private static void Meet(int[] meet, int t, uint mask)
    {
        if (mask != 0xFFFFFFFFu)
        {
            meet[t]++;
        }

        if ((mask & (1u << (t % 32))) == 0u)
        {
            meet[t] += OwnLaneMissing;
        }
    }

    [GpuDeviceFunction]
    private static unsafe UsingScopePointerRecorder Open(long[] log, int t, int id)
    {
        Gpu.SyncThreads();
        fixed (long* p = &log[t])
        {
            return new UsingScopePointerRecorder { Log = p, Id = id };
        }
    }

    // The initializer splits the kernel; the scope itself holds no split point. The log is pinned by the test
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static unsafe void SuspendingInitializerKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        using var a = Open(log, t, 1);
        log[t] = (log[t] * 10) + 5;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LoopThenBarrierKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LoopWithIncrementorKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++, log[t] = (log[t] * 10) + 7)
        {
            Gpu.SyncThreads();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NestedLoopsKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                Gpu.SyncThreads();
                using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                log[t] = (log[t] * 10) + 5;
            }

            Gpu.SyncThreads();
            log[t] = (log[t] * 10) + 9;
        }
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void WhileLoopKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int i = 0;
        while (i < 2)
        {
            Gpu.SyncThreads();
            i++;
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void DoLoopKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int i = 0;
        do
        {
            Gpu.SyncThreads();
            i++;
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }
        while (i < 2);

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ForEachLoopKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        foreach (int one in ones)
        {
            Gpu.SyncThreads();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 4 + one;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void IfElseBranchesKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        if (ones[0] == 1)
        {
            Gpu.SyncThreads();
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
            Gpu.SyncThreads();
            using var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            log[t] = (log[t] * 10) + 8;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SwitchSectionKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        switch (ones[0])
        {
            case 1:
            {
                Gpu.SyncThreads();
                using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                log[t] = (log[t] * 10) + 5;
                break;
            }
            default:
                log[t] = (log[t] * 10) + 7;
                break;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SwitchSectionNestedBlockKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SwitchSectionLabeledBlockKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void TwoDeclarationsKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            using var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            log[t] = (log[t] * 10) + 5;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void TwoDeclaratorsKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            log[t] = (log[t] * 10) + 5;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void DeclaratorReadsEarlierOneKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            log[t] = (log[t] * 10) + Four();
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = a.Id + 1 };
            int Four() => 4;
            int Next() => b.Id + 3;
            log[t] = (log[t] * 10) + Next();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionReadsEarlierDeclaratorKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = Next() };
            int Next() => Current() + 1;
            int Current() => a.Id;
            log[t] = (log[t] * 10) + b.Id + Current();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionReadsEarlierDeclaratorWithoutBarrierInBlockKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = Next() };
            int Next() => a.Id + 1;
            log[t] = (log[t] * 10) + b.Id + Next();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LaterDeclaratorSplitsKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 6;
        using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
            b = new UsingScopeRecorder { Log = log, Slot = t, Id = Warp.ShuffleSync(0xFFFFFFFFu, 3, 0) };
        log[t] = (log[t] * 10) + b.Id;
    }
#pragma warning disable CS0162 // The call that the goto jumps over is the form under test
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UnreachedCallToDiscardKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            goto Next;
            _ = Get();
            Next:
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            int Get() => a.Id + 3;
            log[t] = (log[t] * 10) + 1;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }
#pragma warning restore CS0162
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionInInitializerKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = Three() };
            log[t] = (log[t] * 10) + 5;
            int Three() => 3;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void RecursiveFunctionsOfEarlierCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CheckedBlockKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            Gpu.SyncThreads();
            Two();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
            void Two()
            {
                log[t] = (log[t] * 10) + 2;
            }
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BranchInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (t % 4 < 2)
            {
                log[t] = (log[t] * 10) + 4;
            }

            log[t] = (log[t] * 10) + 5;
        }

        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LabeledDeclarationKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int i = 0;
        Again:
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LocalFunctionsAfterDeclarationKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            log[t] = AddDigit(log[t]);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            const int Digit = 6;
            int five = 5;
            long AddDigit(long value) => Shift(value) + Digit;
            long Shift(long value) => value * 10;
            long AddFive(long value) => Shift(value) + five;
            log[t] = AddFive(log[t]);
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedLocalsOfEarlierCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }
#pragma warning disable CS0162 // The call in a branch that never runs is the form under test
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void StackArrayOfUnreachedCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            if (false)
            {
                log[t] = Get();
            }

            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            var digits = new int[] { 1, 2 };
            int Get() => digits[1] + 3;
            log[t] = (log[t] * 10) + Get();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }
#pragma warning restore CS0162
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UnreachedCallInOwnInitializerKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = false ? Get() : 1 };
            int Get() => a.Id + 3;
            log[t] = (log[t] * 10) + Get();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UnreachedCallInLaterDeclaratorKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using UsingScopeRecorder a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 },
                b = new UsingScopeRecorder { Log = log, Slot = t, Id = false ? Get() : a.Id + 1 };
            int Get() => b.Id + 3;
            log[t] = (log[t] * 10) + Get();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }
#pragma warning disable CS0162 // The calls in a branch and a loop that never run are the form under test
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UnreachedCallsOfLabeledFunctionKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            if (false)
            {
                log[t] = Get();
            }

            while (false)
                Show();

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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }
#pragma warning restore CS0162
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UnreachedCallWithoutBarrierInBlockKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = false ? Get() : 1 };
            int Get() => a.Id + 3;
            log[t] = (log[t] * 10) + Get();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedLocalsWithoutBarrierInBlockKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedConditionalOutVarOfEarlierCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedLocalsAcrossTwoDeclarationsKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedLocalOfIndirectCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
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

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LocalOfIndirectCallOnlyKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        First();
        void First() => Keep();
        using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
        int kept;
        void Keep() => kept = 7;
        kept = 3;
        log[t] = (log[t] * 10) + kept;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedLocalOfIndirectCallInLoopKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedPatternVariableKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (i is int picked && picked == 1)
            {
                log[t] = (log[t] * 10) + 4;
            }

            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + picked;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedPatternVariableWithoutSplitAfterKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedNullablePatternVariableKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedNotPatternVariableKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedDeconstructionVariableKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 4;
            var (picked, (other, _)) = (3, (6, 5));
            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + picked;
            log[t] = (log[t] * 10) + other;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionNamedLikeLocalOfEarlierCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionNamedLikeLocalWithoutBarrierInBlockKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionNamedLikeNestedFunctionOfEarlierCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionNamedLikeParameterOfEarlierCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            log[t] = (log[t] * 10) + Next(2);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept = 2;
            static int Next(int other) => other + 1;
            int other() => a.Id + kept;
            log[t] = (log[t] * 10) + other();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionNamedLikeTypeUsedEarlierKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            UsingScopePair pair = default;
            pair.Left = 4;
            log[t] = (log[t] * 10) + pair.Left;
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int kept = 2;
            int UsingScopePair() => a.Id + kept;
            log[t] = (log[t] * 10) + UsingScopePair();
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedMixedDeconstructionKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            Keep(7);
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 4;
            (int first, var (picked, _)) = (1, (2, 3));
            void Keep(int value) => picked = value;
            log[t] = (log[t] * 10) + first;
            log[t] = (log[t] * 10) + picked;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedLabeledLocalKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedLocalBetweenDeclaratorsKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int calls = 0;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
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

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LabeledConstantOfEarlierCallKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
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

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FunctionBeforeDeclarationCalledAfterKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            void First() => Show();
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            int five = 5;
            First();
            void Show() => log[t] = (log[t] * 10) + five;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void RefStructResourceKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Gpu.SyncThreads();
            using var a = new UsingScopeRefRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        Gpu.SyncThreads();
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ContinueBeforeDeclarationKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
            if ((t + i) % 2 == 0)
            {
                continue;
            }

            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ContinueInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if ((t + i) % 2 == 0)
            {
                continue;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ContinueInTwoScopesKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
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

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static unsafe void ContinueInFixedKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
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

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ContinueInSwitchInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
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

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BreakInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            if (Warp.ActiveMask() == 0u)
            {
                return;
            }

            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (t % 2 == 0)
            {
                break;
            }

            log[t] = (log[t] * 10) + 5;
        }

        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ReturnInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            if (Warp.ActiveMask() == 0u)
            {
                return;
            }

            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            if (t % 2 == 0)
            {
                return;
            }

            log[t] = (log[t] * 10) + 5;
        }

        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ForwardGotoInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                if (Warp.ActiveMask() == 0u)
                {
                    return;
                }

                using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
                if (t % 2 == 0)
                {
                    goto Next;
                }

                log[t] = (log[t] * 10) + 5;
            }

            Next:
            Meet(meet, t, Warp.ActiveMask());
            log[t] = (log[t] * 10) + 9;
        }
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BackwardGotoInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int n = 0;
        Again:
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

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

        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ForwardGotoWithinScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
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

        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ScopeThatAlwaysJumpsKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int n = 0;
        Again:
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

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
        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BreakOutOfSwitchInScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            Meet(meet, t, Warp.ActiveMask());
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

            Meet(meet, t, Warp.ActiveMask());
        }

        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BackwardGotoInTwoScopesKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int n = 0;
        Again:
        {
            if (Warp.ActiveMask() == 0u)
            {
                return;
            }

            using var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 };
            using var b = new UsingScopeRecorder { Log = log, Slot = t, Id = 2 };
            n++;
            if (t % 2 == 0 && n < 2)
            {
                goto Again;
            }

            log[t] = (log[t] * 10) + 5;
        }

        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BreakAtScopeEndKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            if (Warp.ActiveMask() == 0u)
            {
                return;
            }

            if (i < t % 2)
            {
                continue;
            }

            Meet(meet, t, Warp.ActiveMask());
            using (var a = new UsingScopeRecorder { Log = log, Slot = t, Id = 1 })
            {
                log[t] = (log[t] * 10) + 5;
                break;
            }
        }

        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ForwardGotoWithinLastScopeKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            if (Warp.ActiveMask() == 0u)
            {
                return;
            }

            if (i < t % 2)
            {
                continue;
            }

            Meet(meet, t, Warp.ActiveMask());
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

        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ForwardGotoWithinScopeOutOfGotoLoopKernel(long[] log, int[] meet, int[] ones)
    {
        int t = ThreadIndex.X;
        int n = 0;
        Again:
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        n++;
        if (n > t % 2)
        {
            Meet(meet, t, Warp.ActiveMask());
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
        Meet(meet, t, Warp.ActiveMask());
        log[t] = (log[t] * 10) + 9;
    }
}
