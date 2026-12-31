#nullable enable
// ReSharper disable All
using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;
using static Kassyi.Curius.Tests.Shared.Differential.UsingSplitCalls;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Mixes its value into the log of its lane when it is disposed.</summary>
public struct UsingSplitRecorder : IDisposable
{
    public long[] Log;
    public int Slot;
    public int Value;

    public void Dispose()
    {
        Log[Slot] = ((Log[Slot] * 31) + Value + 1) % 1000003;
    }
}

/// <summary>A recorder whose <c>using</c> runs the explicit implementation, not the public method.</summary>
public struct UsingSplitExplicitRecorder : IDisposable
{
    public long[] Log;
    public int Slot;
    public int Value;

    void IDisposable.Dispose()
    {
        Log[Slot] = ((Log[Slot] * 31) + Value + 1) % 1000003;
    }

    public void Dispose()
    {
        Log[Slot] = -1;
    }
}

/// <summary>A recorder whose constructor and setter write to the log.</summary>
public struct UsingSplitLoggedRecorder : IDisposable
{
    public long[] Log;
    public int Slot;
    public int Value;

    public UsingSplitLoggedRecorder(long[] log, int slot)
    {
        Log = log;
        Slot = slot;
        Value = 0;
        log[slot] = ((log[slot] * 31) + 11) % 1000003;
    }

    public int Logged
    {
        set => Log[Slot] = ((Log[Slot] * 31) + value + 13) % 1000003;
    }

    public void Dispose()
    {
        Log[Slot] = ((Log[Slot] * 31) + Value + 1) % 1000003;
    }
}

/// <summary>A recorder whose constructor and setter only fill its own fields.</summary>
public struct UsingSplitFilledRecorder : IDisposable
{
    public long[] Log;
    public int Slot;
    public int Value;
    public int Extra;

    public UsingSplitFilledRecorder(long[] log, int slot)
    {
        Log = log;
        Slot = slot;
        Value = 0;
        Extra = 0;
    }

    public int Doubled
    {
        set => Extra = value * 2;
    }

    public void Dispose()
    {
        Log[Slot] = ((Log[Slot] * 31) + Value + Extra + 1) % 1000003;
    }
}

/// <summary>A pair whose sum is computed from its own fields only.</summary>
public struct UsingSplitPair
{
    public int First;
    public int Second;

    public int Sum => (First * 5) + Second;
}

/// <summary>Converts to a number that depends on the log of its lane at that time.</summary>
public struct UsingSplitConversion
{
    public long[] Log;
    public int Slot;
    public int Value;

    public static implicit operator int(UsingSplitConversion source) =>
        source.Value + (int)(source.Log[source.Slot] % 5);
}

/// <summary>The device functions of <see cref="UsingSplitDifferentialKernels"/>.</summary>
public static partial class UsingSplitCalls
{
    [GpuDeviceFunction]
    public static int Log(long[] log, int t, int value)
    {
        log[t] = ((log[t] * 31) + value + 7) % 1000003;
        return value;
    }

    [GpuDeviceFunction]
    public static int LogOut(long[] log, int t, int value, out int next)
    {
        next = value + 1;
        return Log(log, t, value);
    }

    [GpuDeviceFunction]
    public static int Wait(long[] log, int t, int value)
    {
        Log(log, t, value);
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    public static int WaitOut(long[] log, int t, int value, out int next)
    {
        Log(log, t, value);
        Gpu.SyncThreads();
        next = value + 1;
        return value;
    }

    [GpuDeviceFunction]
    public static int FailIfOne(int value) =>
        value == 1 ? throw new InvalidOperationException() : value;

    [GpuDeviceFunction]
    public static int Join(int first, int second) => (first * 7) + second;

    [GpuDeviceFunction]
    public static IEnumerable<int> Numbers()
    {
        yield return 1;
        yield return 2;
        yield return 3;
    }
}

/// <summary>
/// A <c>using</c> with a split point in an initializer. Every initializer, statement and <c>Dispose</c> mixes a number
/// into the log of its lane, so a lost, repeated or misplaced one changes the log.
/// <see cref="UsingSplitDifferentialOracle"/> holds the same bodies as plain C#.
/// </summary>
/// <remarks><c>ones</c> holds two ones that the compiler does not know.</remarks>
[SkipSnapshotConsistency("Verified by UsingSplitDifferentialTests on every path, against the same bodies in plain C#")]
public static partial class UsingSplitDifferentialKernels
{
    [GpuDeviceFunction]
    private static int UsingInScope(long[] log, int t)
    {
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
        return a.Value * b.Value;
    }

    // The second initializer waits: the first resource is open across the split
    [GpuKernel]
    public static void StatementLaterInitializerWaitsKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
               b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) })
        {
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void DeclarationLaterInitializerWaitsKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // On stacks: the state machine refuses a later initializer that waits in such a block (CURI0062)
    [GpuKernel]
    public static void DeclarationInCheckedBlockKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, a.Value + 1) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void DeclarationInUncheckedBlockKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        unchecked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, a.Value + 1) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void DeclarationAfterBarrierInBlockKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            Log(log, t, 2);
            Gpu.SyncThreads();
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = Warp.ShuffleSync(0xFFFFFFFFu, Log(log, t, 4), 0)
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // The state machine flattens the loop, so nothing but the lowering of the using ends the scope
    [GpuKernel]
    public static void DeclarationInLoopKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4 + i) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void DeclarationInBranchKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        if (ones[0] == 1)
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            Log(log, t, a.Value + b.Value);
        }
        else
        {
            Log(log, t, 6);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void DeclarationInSwitchSectionKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        switch (ones[0])
        {
            case 1:
            {
                using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
                    b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
                Log(log, t, a.Value + b.Value);
                break;
            }
            default:
                Log(log, t, 6);
                break;
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ThreeVariablesKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 3) },
               b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) + a.Value },
               c = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 5) + b.Value })
        {
            Log(log, t, a.Value + b.Value + c.Value);
        }

        Log(log, t, 8);
    }

    // continue, break and the end of the body leave the scope
    [GpuKernel]
    public static void JumpsOutOfScopeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 + i },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            if (i == 1)
            {
                continue;
            }

            if (i == 2)
            {
                break;
            }

            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ReturnInScopeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
               b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) })
        {
            if (ones[1] == 1)
            {
                Log(log, t, a.Value + b.Value);
                return;
            }
        }

        Log(log, t, 8);
    }

    // C# evaluates the first argument, which writes the log, before the call that waits
    [GpuKernel]
    public static void ArgumentBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = Join(Log(log, t, 3), Wait(log, t, 4))
               })
        {
            Log(log, t, a.Value);
        }

        Log(log, t, 8);
    }

    // A using without a variable
    [GpuKernel]
    public static void ExpressionWaitsKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (new UsingSplitRecorder { Log = log, Slot = t, Value = Join(Log(log, t, 3), Wait(log, t, 4)) })
        {
            Log(log, t, 6);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ExpressionShufflesKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = Join(Log(log, t, 3), Warp.ShuffleSync(0xFFFFFFFFu, Log(log, t, 4), 0))
               })
        {
            Log(log, t, 6);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ExpressionInLoopKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            using (new UsingSplitRecorder { Log = log, Slot = t, Value = Join(Log(log, t, 3), Wait(log, t, 4 + i)) })
            {
                if (i == 1)
                {
                    continue;
                }

                if (i == 2)
                {
                    break;
                }

                Log(log, t, 6);
            }

            Log(log, t, 7);
        }

        Log(log, t, 8);
    }

    // The expression of a using without a variable declares one, with and without a split point
    [GpuKernel]
    public static void ExpressionDeclaresVariableKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (new UsingSplitRecorder { Log = log, Slot = t, Value = LogOut(log, t, 3, out int q) * q })
        {
            Log(log, t, q);
        }

        using (new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = LogOut(log, t, 5, out int q) * Wait(log, t, 4) + q
               })
        {
            Log(log, t, q);
        }

        Log(log, t, 8);
    }

    // C# scopes q to each using, so two of them may stand side by side
    [GpuKernel]
    public static void OutVariablesKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = LogOut(log, t, 3, out int q) * Wait(log, t, 4) + q
               })
        {
            Log(log, t, a.Value + q);
        }

        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = WaitOut(log, t, 5, out int q) + q
               })
        {
            Log(log, t, a.Value + q);
        }

        Log(log, t, 8);
    }

    // The frame of a call that waits writes its out argument on the last resume, also a discarded one
    [GpuKernel]
    public static void DiscardedOutArgumentsKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = Log(log, t, 3) * WaitOut(log, t, 4, out _)
               })
        {
            Log(log, t, a.Value);
        }

        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = WaitOut(log, t, 5, out int _)
               })
        {
            Log(log, t, a.Value);
        }

        {
            using UsingSplitRecorder a = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = WaitOut(log, t, 6, out var _)
                };
            Log(log, t, a.Value);
        }

        int plain = Log(log, t, 3) * WaitOut(log, t, 7, out _);
        Log(log, t, plain);
    }

    // A variable may have the name _, and then the argument is no discard
    [GpuKernel]
    public static void OutArgumentNamedUnderscoreKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int _ = 9;
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = WaitOut(log, t, 4, out _) })
        {
            Log(log, t, a.Value + _);
        }

        Log(log, t, 8);
    }

    // The using lives in the frame of a device function that the kernel resumes
    [GpuKernel]
    public static void DeviceFunctionScopeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        Log(log, t, UsingInScope(log, t));
        Log(log, t, 8);
    }

    // The scope of a labeled using declaration holds a split point: only the state that ends it disposes it
    [GpuKernel]
    public static void LabeledDeclarationBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            if (i == ones[0])
            {
                goto open;
            }

            Log(log, t, 9);
            open:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3 + i) };
            Log(log, t, Wait(log, t, 4));
            if (i == 1)
            {
                continue;
            }

            Log(log, t, Wait(log, t, 5));
            if (i == 2)
            {
                break;
            }

            Log(log, t, a.Value);
        }

        Log(log, t, 8);
    }

    // C# calls the implementation of the interface, not the public method of the same name
    [GpuKernel]
    public static void ExplicitDisposeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitExplicitRecorder a = new UsingSplitExplicitRecorder
               {
                   Log = log, Slot = t,
                   Value = Log(log, t, 3)
               },
               b = new UsingSplitExplicitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) })
        {
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // Reading the mask makes the stack models lower the kernel too. C# scopes q to each using
    [GpuKernel]
    public static void ActiveMaskBeforeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        if (ones[0] == 1)
        {
            Log(log, t, Warp.ActiveMask() != 0u ? 1 : 0);
        }

        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = LogOut(log, t, 3, out int q) * Wait(log, t, 4) + q
               },
               b = new UsingSplitRecorder { Log = log, Slot = t, Value = Join(Log(log, t, 5), Wait(log, t, a.Value)) })
        {
            Log(log, t, a.Value + b.Value + q);
        }

        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = LogOut(log, t, 2, out int q) * Wait(log, t, 6) + q
               })
        {
            Log(log, t, a.Value + q);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ForEachBodyKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        foreach (int one in ones)
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = one },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            if (one == t)
            {
                continue;
            }

            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // The body of the foreach is copied into the iterator, so its goto to a later state has no place in the source
    [GpuKernel]
    public static void ForEachBodyJumpsToStateKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            if (ones[0] == 1)
            {
                goto open;
            }

            Log(log, t, 9);
            open:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            Log(log, t, Warp.ShuffleSync(0xFFFFFFFFu, 5, 0));
            foreach (int n in Numbers())
            {
                if (n == 2)
                {
                    goto done;
                }

                Log(log, t, n);
            }

            Log(log, t, Warp.ShuffleSync(0xFFFFFFFFu, 6, 0));
        }

        done:
        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ForEachBodyJumpsToCaseKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        switch (ones[0])
        {
            case 1:
            {
                using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
                    b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
                foreach (int n in Numbers())
                {
                    if (n == 2)
                    {
                        goto case 2;
                    }

                    Log(log, t, n);
                }

                break;
            }
            case 2:
                Log(log, t, 6);
                break;
        }

        Log(log, t, 8);
    }

    // The IR leaves this shuffle, so the syntax passes carry q and p into the later state
    [GpuKernel]
    public static void OutVariableOfEarlierInitializerKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = LogOut(log, t, 3, out int q)
               },
               b = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = ones[0] is int p && Warp.ShuffleSync(0xFFFFFFFFu, p, 0) == 1 ? p + 3 : (p = 9)
               })
        {
            Log(log, t, a.Value + b.Value + q + p);
        }

        Log(log, t, 8);
    }

    // The IR leaves this declaration, so the syntax passes split its variables
    [GpuKernel]
    public static void DeclarationWithSwitchExpressionKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = (ones[0] switch { 1 => 2, _ => 3 }) + Wait(log, t, 4)
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // The IR leaves these declarations, and an operand with an effect is before the wait: the state machine cannot keep
    // the order, so the kernels run on stacks
    [GpuKernel]
    public static void EffectBeforeWaitInBlockKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            Gpu.SyncThreads();
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5))
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void EffectBeforeWaitInCheckedBlockKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5))
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void EffectBeforeWaitInLoopKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 2; i++)
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5))
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void CheckedOperandWaitsKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            Gpu.SyncThreads();
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = checked(Join(Log(log, t, 4) + t, Wait(log, t, 5)))
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ConversionBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            Gpu.SyncThreads();
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = Join(new UsingSplitConversion { Log = log, Slot = t, Value = 4 }, Wait(log, t, 5))
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // No split in front of the using, so only the pattern variable moves the kernel to stacks
    [GpuKernel]
    public static void PatternInFirstWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = ones[0] is int p ? Wait(log, t, p) : 0
            };
        Log(log, t, a.Value + b.Value);
    }

    // The left operand of the sum moves in front of the statement with the wait, and changes the first argument
    [GpuKernel]
    public static void LeftOperandMovedWithWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int k = 2;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = checked(Join(k, ++k + Wait(log, t, 5)))
            };
        Log(log, t, a.Value + b.Value + k);
    }

    // The condition moves in front of the statement with the wait, and changes the first argument
    [GpuKernel]
    public static void ConditionMovedWithWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int k = 2;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = checked(Join(k, k++ > 1 ? Wait(log, t, 5) : 1))
            };
        Log(log, t, a.Value + b.Value + k);
    }

    // No split in front of the using, so only the conversion moves the kernel to stacks
    [GpuKernel]
    public static void ConversionInFirstWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = Join(new UsingSplitConversion { Log = log, Slot = t, Value = 4 }, Wait(log, t, 5))
            };
        Log(log, t, a.Value + b.Value);
    }

    // The state machine saves the left operand of the sum in front of the statement, where p is not declared
    [GpuKernel]
    public static void PatternReadBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = ones[0] is int p ? p + Wait(log, t, 5) : 0
            };
        Log(log, t, a.Value + b.Value);
    }

    // Pattern variables spelled like a member and like a parameter: the names after the wait are not the variables
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void PatternNamedLikeMemberOnStateMachineKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using UsingSplitRecorder a = new UsingSplitRecorder
            {
                Log = log,
                Value = Join(ones[0] is int Value ? Value : 0, Wait(log, t, 5)),
                Slot = t
            },
            b = new UsingSplitRecorder
            {
                Log = log, Value = Join(first: ones[0] is int second ? 4 : 0, second: Wait(log, t, 6)), Slot = t
            };
        Log(log, t, a.Value + b.Value);
    }

    [GpuKernel]
    public static void PatternBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            Gpu.SyncThreads();
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = ones[0] is int p ? Wait(log, t, p) : 0
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // The scope of a using with a label, which may hold a wait
    [GpuKernel]
    public static void EffectBeforeWaitUnderLabelKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            opened:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            int q = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5));
            Log(log, t, a.Value + q);
        }

        Log(log, t, 8);
    }

    // An out variable that is read after the next wait lives in the frame
    [GpuKernel]
    public static void OutVariableAcrossWaitUnderLabelKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            opened:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            checked
            {
                int q = ones[0];
                Gpu.SyncThreads();
                q += LogOut(log, t, 5, out int next);
                Log(log, t, next);
                Gpu.SyncThreads();
                Log(log, t, q + next);
            }

            Log(log, t, a.Value);
        }

        Log(log, t, 8);
    }

    // The same without a using
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void OutVariableAcrossWaitInBlockKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            int q = ones[0];
            Gpu.SyncThreads();
            q += LogOut(log, t, 5, out int next);
            Log(log, t, next);
            Gpu.SyncThreads();
            Log(log, t, q + next);
        }

        Log(log, t, 8);
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void OutVariableAcrossWaitInSectionKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        switch (ones[0])
        {
            case 1:
                int q = ones[0];
                Gpu.SyncThreads();
                q += LogOut(log, t, 5, out int next);
                Log(log, t, next);
                Gpu.SyncThreads();
                Log(log, t, q + next);
                break;
            default:
                break;
        }

        Log(log, t, 8);
    }

    [GpuDeviceFunction]
    private static int JoinAfterSwitch(long[] log, int[] ones, int t)
    {
        int q = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5));
        return q;
    }

    [GpuDeviceFunction]
    private static int UsingInCheckedScope(long[] log, int t)
    {
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            return a.Value * b.Value;
        }
    }

    // A using that needs stacks, and a statement outside its scope that the state machine runs out of order: the whole
    // kernel stays on stacks
    [GpuKernel]
    public static void StatementAfterScopeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            Log(log, t, a.Value + b.Value);
        }

        int q = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5));
        Log(log, t, q);
        Log(log, t, 8);
    }

    // The same with the statement in a device function
    [GpuKernel]
    public static void StatementInCalleeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, JoinAfterSwitch(log, ones, t));
        Log(log, t, 8);
    }

    // The same with the using in a device function
    [GpuKernel]
    public static void ScopeInCalleeKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        Log(log, t, UsingInCheckedScope(log, t));
        int q = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5));
        Log(log, t, q);
        Log(log, t, 8);
    }

    // The wait reads what an earlier operand assigns
    [GpuKernel]
    public static void AssignmentBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int k = 2;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = Join(k = 4, Wait(log, t, k))
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, k);
    }

    // The setter and the constructor run before the wait of a later member
    [GpuKernel]
    public static void SetterBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            using UsingSplitLoggedRecorder unused = new UsingSplitLoggedRecorder(log, t),
                b = new UsingSplitLoggedRecorder
                {
                    Log = log, Slot = t, Logged = 4,
                    Value = Wait(log, t, 5)
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ConstructorBeforeWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            using UsingSplitLoggedRecorder unused = new UsingSplitLoggedRecorder(log, t),
                b = new UsingSplitLoggedRecorder(log, t) { Value = Wait(log, t, 5) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // The same outside a checked block, where only the statement of the using is asked
    [GpuKernel]
    public static void SetterInLaterInitializerKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            using UsingSplitLoggedRecorder a = new UsingSplitLoggedRecorder(log, t) { Value = 3 },
                b = new UsingSplitLoggedRecorder
                {
                    Log = log, Slot = t, Logged = 4,
                    Value = Wait(log, t, 5)
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    [GpuKernel]
    public static void ConstructorInLaterInitializerKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        {
            using UsingSplitLoggedRecorder a = new UsingSplitLoggedRecorder(log, t) { Value = 3 },
                b = new UsingSplitLoggedRecorder(log, t) { Value = Wait(log, t, 5) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // The wait changes none of the operands before it, so the state machine gives the C# value
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void OperandsWithoutEffectOnStateMachineKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int x = 5;
        int? none = null;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = Join(x switch { 0 => 4, _ => 6 }, Wait(log, t, 5))
            },
            c = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = checked(Join(x > 3 ? 1 : 2, Wait(log, t, 5)))
            },
            d = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join(none ?? 3, Wait(log, t, 5))) },
            e = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = checked(Join(new UsingSplitPair { First = x }.Sum, Wait(log, t, 5)))
            },
            f = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join((int)(long)x, Wait(log, t, 5))) },
            g = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join(x + 1, Wait(log, t, 5))) },
            h = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join(10 / x, Wait(log, t, 5))) },
            i = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join(-x, Wait(log, t, 5))) },
            j = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join(ones[0], Wait(log, t, 5))) },
            k = a with { Value = Wait(log, t, 5) },
            l = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = Join(ones[0] switch { 0 => 4, _ => 6 }, Wait(log, t, ones[0]))
            },
            m = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = Join(ones[0] switch { 0 => 4, _ => 6 }, Warp.ShuffleSync(0xFFFFFFFFu, ones[0], 0))
            };
        Log(log, t, b.Value + c.Value + d.Value + e.Value + f.Value + g.Value + h.Value + i.Value + j.Value);
        Log(log, t, k.Value + l.Value + m.Value);
    }

    // The order of a constructor or a setter that only fills the new value cannot be seen
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FilledBeforeWaitOnStateMachineKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int x = 5;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 };
        using UsingSplitFilledRecorder b = new UsingSplitFilledRecorder { Log = log, Slot = t, Value = 4 },
            c = new UsingSplitFilledRecorder(log, t)
            {
                Doubled = x,
                Value = Join(x switch { 0 => 4, _ => 6 }, Wait(log, t, 5))
            };
        Log(log, t, a.Value + b.Value + c.Value + c.Extra);
    }

    // The same with a warp shuffle in a using statement
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FilledBeforeShuffleOnStateMachineKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitFilledRecorder a = new UsingSplitFilledRecorder(log, t) { Value = 1 },
               b = new UsingSplitFilledRecorder(log, t)
               {
                   Doubled = 4,
                   Value = Warp.ShuffleSync(0xFFFFFFFFu, ones[0] + 5, 0)
               })
        {
            Log(log, t, a.Value + b.Value);
        }
    }

    [GpuDeviceFunction]
    private static ref long WaitAt(long[] log, int t)
    {
        Gpu.SyncThreads();
        return ref log[t];
    }

    // The state machine loses the write through the returned reference (#3323), so the using must not bring the kernel
    // there
    [GpuKernel]
    public static void RefReturnBesideCheckedBlockKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        WaitAt(log, t) = 5;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 5) };
            Log(log, t, a.Value + b.Value);
        }
    }

    [GpuDeviceFunction]
    private static int SumInUsing(long[] log, int t, int x)
    {
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
            b = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join(x + 1, Wait(log, t, 5))) };
        return a.Value + b.Value;
    }

    // The sum overflows before the wait writes to the log
    [GpuKernel]
    public static void OverflowBeforeWaitKernel(long[] log, int x)
    {
        int t = ThreadIndex.X;
        Log(log, t, SumInUsing(log, t, x));
    }

    // The second variable of the loop reads the first one
    [GpuKernel]
    public static void ForInitializerUnderLabelKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        checked
        {
            opened:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            for (int m = 4, i = checked(Wait(log, t, m)); i < 6; i++)
            {
                Log(log, t, i);
            }

            Log(log, t, a.Value);
        }

        Log(log, t, 8);
    }

    // A single initializer is lowered as without the using, so the state machine accepts it
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void OperandsKeptOnStateMachineKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int k = 2;
        using UsingSplitRecorder a = new UsingSplitRecorder
        {
            Log = log, Slot = t,
            Value = checked((k += 2) + Wait(log, t, k))
        };
        using UsingSplitRecorder b = new UsingSplitRecorder
        {
            Log = log, Slot = t,
            Value = checked((int)(log[t] % 7) + Wait(log, t, 5))
        };
        using UsingSplitRecorder c = new UsingSplitRecorder
        {
            Log = log, Slot = t,
            Value = checked(~Log(log, t, 3) + Wait(log, t, 5))
        };
        using UsingSplitRecorder d = new UsingSplitRecorder
        {
            Log = log, Slot = t,
            Value = checked(new UsingSplitLoggedRecorder(log, t).Slot + Wait(log, t, 5))
        };
        using UsingSplitRecorder e = new UsingSplitRecorder
        {
            Log = log, Slot = t,
            Value = checked((log[t] % 2 == 0 ? Log(log, t, 3) : Log(log, t, 4)) + Wait(log, t, 5))
        };
        Log(log, t, a.Value + b.Value + c.Value + d.Value + e.Value + k);
    }

    // The state machine does not split the switch, so the kernel runs on stacks
    [GpuKernel]
    public static void StatementInNullableSwitchKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        int? chosen = ones[0];
        switch (chosen)
        {
            case 1:
                using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                       b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) })
                {
                    Log(log, t, a.Value + b.Value);
                }

                break;
            default:
                Log(log, t, 9);
                break;
        }

        Log(log, t, 8);
    }

    // Two variables of one name and different types get different names in the frame
    [GpuKernel]
    public static void SameNameOfTwoTypesKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
               b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) })
        {
            Log(log, t, a.Value + b.Value);
        }

        using (UsingSplitExplicitRecorder a = new UsingSplitExplicitRecorder { Log = log, Slot = t, Value = 5 },
               b = new UsingSplitExplicitRecorder { Log = log, Slot = t, Value = Wait(log, t, 6) })
        {
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    // No split point: the switch stays, and the copy of the foreach body does not hold it. Each jump leaves the using
    [GpuKernel]
    public static void ForEachBodyJumpsToCaseWithoutWaitKernel(long[] log, int[] ones)
    {
        int t = ThreadIndex.X;
        switch (ones[0])
        {
            case 1:
                foreach (int n in Numbers())
                {
                    using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = n + 3 };
                    if (n == 2)
                    {
                        goto case 2;
                    }

                    Log(log, t, n);
                }

                break;
            case 2:
                foreach (int n in Numbers())
                {
                    using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = n + 4 };
                    if (n == 3)
                    {
                        goto default;
                    }

                    Log(log, t, n);
                }

                break;
            default:
                Log(log, t, 6);
                break;
        }

        Log(log, t, 8);
    }

    // failing: 0 the first initializer, 1 the second one after its wait, 2 the body, any other value nothing
    [GpuKernel]
    public static void FailureKernel(long[] log, int failing)
    {
        int t = ThreadIndex.X;
        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = FailIfOne(failing == 0 ? 1 : 3)
               },
               b = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = Wait(log, t, 4) + FailIfOne(failing == 1 ? 1 : 3)
               })
        {
            Log(log, t, FailIfOne(failing == 2 ? 1 : 6));
        }

        Log(log, t, 8);
    }
}
