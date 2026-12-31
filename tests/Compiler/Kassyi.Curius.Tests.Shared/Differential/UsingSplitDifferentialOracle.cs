#nullable enable
// ReSharper disable All
using System.Collections.Generic;
using static Kassyi.Curius.Tests.Shared.Differential.UsingSplitPlainCalls;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The bodies of <see cref="UsingSplitDifferentialKernels"/> as plain C#: the split points are left out, as they change
/// no value of a single lane.
/// </summary>
internal static class UsingSplitDifferentialOracle
{
    private static int UsingInScope(long[] log, int t)
    {
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
        return a.Value * b.Value;
    }

    public static void StatementLaterInitializerWaits(int t, long[] log, int[] ones)
    {
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
               b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) })
        {
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void DeclarationLaterInitializerWaits(int t, long[] log, int[] ones)
    {
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void DeclarationInCheckedBlock(int t, long[] log, int[] ones)
    {
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, a.Value + 1) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void DeclarationInUncheckedBlock(int t, long[] log, int[] ones)
    {
        unchecked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, a.Value + 1) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void DeclarationAfterBarrierInBlock(int t, long[] log, int[] ones)
    {
        {
            Log(log, t, 2);
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder
                {
                    Log = log, Slot = t,
                    Value = Log(log, t, 4)
                };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void DeclarationInLoop(int t, long[] log, int[] ones)
    {
        for (int i = 0; i < 2; i++)
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4 + i) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void DeclarationInBranch(int t, long[] log, int[] ones)
    {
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

    public static void DeclarationInSwitchSection(int t, long[] log, int[] ones)
    {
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

    public static void ThreeVariables(int t, long[] log, int[] ones)
    {
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 3) },
               b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) + a.Value },
               c = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 5) + b.Value })
        {
            Log(log, t, a.Value + b.Value + c.Value);
        }

        Log(log, t, 8);
    }

    public static void JumpsOutOfScope(int t, long[] log, int[] ones)
    {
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

    public static void ReturnInScope(int t, long[] log, int[] ones)
    {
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

    public static void ArgumentBeforeWait(int t, long[] log, int[] ones)
    {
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

    public static void ExpressionWaits(int t, long[] log, int[] ones)
    {
        using (new UsingSplitRecorder { Log = log, Slot = t, Value = Join(Log(log, t, 3), Wait(log, t, 4)) })
        {
            Log(log, t, 6);
        }

        Log(log, t, 8);
    }

    public static void ExpressionShuffles(int t, long[] log, int[] ones)
    {
        using (new UsingSplitRecorder { Log = log, Slot = t, Value = Join(Log(log, t, 3), Log(log, t, 4)) })
        {
            Log(log, t, 6);
        }

        Log(log, t, 8);
    }

    public static void ExpressionInLoop(int t, long[] log, int[] ones)
    {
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

    public static void ExpressionDeclaresVariable(int t, long[] log, int[] ones)
    {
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

    public static void OutVariables(int t, long[] log, int[] ones)
    {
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

    public static void DiscardedOutArguments(int t, long[] log, int[] ones)
    {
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

    public static void OutArgumentNamedUnderscore(int t, long[] log, int[] ones)
    {
        int _ = 9;
        using (UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = WaitOut(log, t, 4, out _) })
        {
            Log(log, t, a.Value + _);
        }

        Log(log, t, 8);
    }

    public static void DeviceFunctionScope(int t, long[] log, int[] ones)
    {
        Log(log, t, UsingInScope(log, t));
        Log(log, t, 8);
    }

    public static void LabeledDeclarationBeforeWait(int t, long[] log, int[] ones)
    {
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

    public static void ExplicitDispose(int t, long[] log, int[] ones)
    {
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

    public static void ActiveMaskBefore(int t, long[] log, int[] ones)
    {
        if (ones[0] == 1)
        {
            Log(log, t, 1);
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

    public static void ForEachBody(int t, long[] log, int[] ones)
    {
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

    public static void ForEachBodyJumpsToState(int t, long[] log, int[] ones)
    {
        {
            if (ones[0] == 1)
            {
                goto open;
            }

            Log(log, t, 9);
            open:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            Log(log, t, 5);
            foreach (int n in Numbers())
            {
                if (n == 2)
                {
                    goto done;
                }

                Log(log, t, n);
            }

            Log(log, t, 6);
        }

        done:
        Log(log, t, 8);
    }

    public static void ForEachBodyJumpsToCase(int t, long[] log, int[] ones)
    {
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

    public static void OutVariableOfEarlierInitializer(int t, long[] log, int[] ones)
    {
        using (UsingSplitRecorder a = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = LogOut(log, t, 3, out int q)
               },
               b = new UsingSplitRecorder
               {
                   Log = log, Slot = t,
                   Value = ones[0] is int p && p == 1 ? p + 3 : (p = 9)
               })
        {
            Log(log, t, a.Value + b.Value + q + p);
        }

        Log(log, t, 8);
    }

    public static void DeclarationWithSwitchExpression(int t, long[] log, int[] ones)
    {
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

    public static void EffectBeforeWaitInBlock(int t, long[] log, int[] ones)
    {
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

    public static void EffectBeforeWaitInCheckedBlock(int t, long[] log, int[] ones)
    {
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

    public static void EffectBeforeWaitInLoop(int t, long[] log, int[] ones)
    {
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

    public static void CheckedOperandWaits(int t, long[] log, int[] ones)
    {
        {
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

    public static void ConversionBeforeWait(int t, long[] log, int[] ones)
    {
        {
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

    public static void PatternInFirstWait(int t, long[] log, int[] ones)
    {
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = ones[0] is int p ? Wait(log, t, p) : 0
            };
        Log(log, t, a.Value + b.Value);
    }

    public static void LeftOperandMovedWithWait(int t, long[] log, int[] ones)
    {
        int k = 2;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = checked(Join(k, ++k + Wait(log, t, 5)))
            };
        Log(log, t, a.Value + b.Value + k);
    }

    public static void ConditionMovedWithWait(int t, long[] log, int[] ones)
    {
        int k = 2;
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = checked(Join(k, k++ > 1 ? Wait(log, t, 5) : 1))
            };
        Log(log, t, a.Value + b.Value + k);
    }

    public static void ConversionInFirstWait(int t, long[] log, int[] ones)
    {
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = Join(new UsingSplitConversion { Log = log, Slot = t, Value = 4 }, Wait(log, t, 5))
            };
        Log(log, t, a.Value + b.Value);
    }

    public static void PatternReadBeforeWait(int t, long[] log, int[] ones)
    {
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
            b = new UsingSplitRecorder
            {
                Log = log, Slot = t,
                Value = ones[0] is int p ? p + Wait(log, t, 5) : 0
            };
        Log(log, t, a.Value + b.Value);
    }

    public static void PatternNamedLikeMemberOnStateMachine(int t, long[] log, int[] ones)
    {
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

    public static void PatternBeforeWait(int t, long[] log, int[] ones)
    {
        {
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

    public static void EffectBeforeWaitUnderLabel(int t, long[] log, int[] ones)
    {
        checked
        {
            opened:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            int q = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5));
            Log(log, t, a.Value + q);
        }

        Log(log, t, 8);
    }

    public static void OutVariableAcrossWaitUnderLabel(int t, long[] log, int[] ones)
    {
        {
            opened:
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            checked
            {
                int q = ones[0];
                q += LogOut(log, t, 5, out int next);
                Log(log, t, next);
                Log(log, t, q + next);
            }

            Log(log, t, a.Value);
        }

        Log(log, t, 8);
    }

    public static void OutVariableAcrossWaitInBlock(int t, long[] log, int[] ones)
    {
        {
            int q = ones[0];
            q += LogOut(log, t, 5, out int next);
            Log(log, t, next);
            Log(log, t, q + next);
        }

        Log(log, t, 8);
    }

    public static void OutVariableAcrossWaitInSection(int t, long[] log, int[] ones)
    {
        switch (ones[0])
        {
            case 1:
                int q = ones[0];
                q += LogOut(log, t, 5, out int next);
                Log(log, t, next);
                Log(log, t, q + next);
                break;
            default:
                break;
        }

        Log(log, t, 8);
    }

    public static void StatementInNullableSwitch(int t, long[] log, int[] ones)
    {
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

    public static void SameNameOfTwoTypes(int t, long[] log, int[] ones)
    {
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

    public static void ForEachBodyJumpsToCaseWithoutWait(int t, long[] log, int[] ones)
    {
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

    private static int JoinAfterSwitch(long[] log, int[] ones, int t)
    {
        int q = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5));
        return q;
    }

    private static int UsingInCheckedScope(long[] log, int t)
    {
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            return a.Value * b.Value;
        }
    }

    public static void StatementAfterScope(int t, long[] log, int[] ones)
    {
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

    public static void StatementInCallee(int t, long[] log, int[] ones)
    {
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 4) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, JoinAfterSwitch(log, ones, t));
        Log(log, t, 8);
    }

    public static void ScopeInCallee(int t, long[] log, int[] ones)
    {
        Log(log, t, UsingInCheckedScope(log, t));
        int q = Join(ones[0] switch { 0 => Log(log, t, 4), _ => Log(log, t, 6) }, Wait(log, t, 5));
        Log(log, t, q);
        Log(log, t, 8);
    }

    public static void AssignmentBeforeWait(int t, long[] log, int[] ones)
    {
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

    public static void SetterBeforeWait(int t, long[] log, int[] ones)
    {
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

    public static void ConstructorBeforeWait(int t, long[] log, int[] ones)
    {
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) };
            using UsingSplitLoggedRecorder unused = new UsingSplitLoggedRecorder(log, t),
                b = new UsingSplitLoggedRecorder(log, t) { Value = Wait(log, t, 5) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void SetterInLaterInitializer(int t, long[] log, int[] ones)
    {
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

    public static void ConstructorInLaterInitializer(int t, long[] log, int[] ones)
    {
        {
            using UsingSplitLoggedRecorder a = new UsingSplitLoggedRecorder(log, t) { Value = 3 },
                b = new UsingSplitLoggedRecorder(log, t) { Value = Wait(log, t, 5) };
            Log(log, t, a.Value + b.Value);
        }

        Log(log, t, 8);
    }

    public static void OperandsWithoutEffectOnStateMachine(int t, long[] log, int[] ones)
    {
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
                Value = Join(ones[0] switch { 0 => 4, _ => 6 }, ones[0])
            };
        Log(log, t, b.Value + c.Value + d.Value + e.Value + f.Value + g.Value + h.Value + i.Value + j.Value);
        Log(log, t, k.Value + l.Value + m.Value);
    }

    public static void FilledBeforeWaitOnStateMachine(int t, long[] log, int[] ones)
    {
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

    public static void FilledBeforeShuffleOnStateMachine(int t, long[] log, int[] ones)
    {
        using (UsingSplitFilledRecorder a = new UsingSplitFilledRecorder(log, t) { Value = 1 },
               b = new UsingSplitFilledRecorder(log, t)
               {
                   Doubled = 4,
                   Value = ones[0] + 5
               })
        {
            Log(log, t, a.Value + b.Value);
        }
    }

    public static void RefReturnBesideCheckedBlock(int t, long[] log, int[] ones)
    {
        log[t] = 5;
        checked
        {
            using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = Log(log, t, 3) },
                b = new UsingSplitRecorder { Log = log, Slot = t, Value = Wait(log, t, 5) };
            Log(log, t, a.Value + b.Value);
        }
    }

    public static void OverflowBeforeWait(int t, long[] log, int x)
    {
        using UsingSplitRecorder a = new UsingSplitRecorder { Log = log, Slot = t, Value = 3 },
            b = new UsingSplitRecorder { Log = log, Slot = t, Value = checked(Join(x + 1, Wait(log, t, 5))) };
        Log(log, t, a.Value + b.Value);
    }

    public static void ForInitializerUnderLabel(int t, long[] log, int[] ones)
    {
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

    public static void OperandsKeptOnStateMachine(int t, long[] log, int[] ones)
    {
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

    public static void Failure(int t, long[] log, int failing)
    {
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

/// <summary>The calls of <see cref="UsingSplitCalls"/> without their split points.</summary>
internal static class UsingSplitPlainCalls
{
    public static int Log(long[] log, int t, int value) => UsingSplitCalls.Log(log, t, value);

    public static int LogOut(long[] log, int t, int value, out int next) =>
        UsingSplitCalls.LogOut(log, t, value, out next);

    public static int Wait(long[] log, int t, int value) => UsingSplitCalls.Log(log, t, value);

    public static int WaitOut(long[] log, int t, int value, out int next) =>
        UsingSplitCalls.LogOut(log, t, value, out next);

    public static int FailIfOne(int value) => UsingSplitCalls.FailIfOne(value);

    public static int Join(int first, int second) => UsingSplitCalls.Join(first, second);

    public static IEnumerable<int> Numbers() => [1, 2, 3];
}
