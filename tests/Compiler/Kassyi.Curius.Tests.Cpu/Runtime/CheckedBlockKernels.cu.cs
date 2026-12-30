#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>Appends the digit 1 to an element when it is disposed.</summary>
internal struct AppendOneGuard : IDisposable
{
    public int[] Target;
    public int Index;

    public void Dispose() => Target[Index] = Target[Index] * 10 + 1;
}

/// <summary>
/// Kernels on the state machine whose <c>checked</c> or <c>unchecked</c> block holds a barrier, so that the lowering takes
/// the block away (#3150). The operator after the barrier overflows for the largest <c>x</c>, one kernel per place that an
/// operator can stand in.
/// </summary>
[SkipSnapshotConsistency("Run by CheckedBlockTests, which checks the values and the overflows")]
internal static partial class CheckedBlockKernels
{
    // What the other thread wrote before the barrier
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ExchangeKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            data[t] = x + t;
            Gpu.SyncThreads();
            int other = data[t ^ 1];
            Gpu.SyncThreads();
            data[t] = other;
        }
    }

    // A warp shuffle in place of the barrier
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ShuffleKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            data[t] = Warp.ShuffleSync(0xFFFFFFFFu, x, t) + 1;
        }
    }

    // An unchecked operator around a shuffle, inside the checked block
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UncheckedShuffleKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            data[t] = unchecked(x + 1 + Warp.ShuffleSync(0xFFFFFFFFu, 0, t));
        }
    }

    // A using declaration after the barrier: its resource is disposed at the end of the block, before the statement
    // after it
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingAfterBarrierKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            Gpu.SyncThreads();
            using var guard = new AppendOneGuard { Target = data, Index = t };
            data[t] = x;
        }

        data[t] = data[t] * 10 + 2;
    }

    // The same in a block without a keyword
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingInPlainBlockKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        {
            Gpu.SyncThreads();
            using var guard = new AppendOneGuard { Target = data, Index = t };
            data[t] = x;
        }

        data[t] = data[t] * 10 + 2;
    }

    // The other calls that split the state machine, in place of the barrier
    [GpuKernel(CpuExecutionModel.StateMachine, Cooperative = true)]
    public static void UsingAfterGridBarrierKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        {
            Gpu.SyncGrid();
            using var guard = new AppendOneGuard { Target = data, Index = t };
            data[t] = x;
        }

        data[t] = data[t] * 10 + 2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingAfterActiveMaskKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        {
            data[t] = (int)Warp.ActiveMask();
            using var guard = new AppendOneGuard { Target = data, Index = t };
            data[t] = x;
        }

        data[t] = data[t] * 10 + 2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingAfterSuspendingCallKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        {
            Wait();
            using var guard = new AppendOneGuard { Target = data, Index = t };
            data[t] = x;
        }

        data[t] = data[t] * 10 + 2;
    }

    [GpuDeviceFunction]
    private static void Wait() => Gpu.SyncThreads();

    // The same in an unsafe block inside the checked one, with a barrier after them
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static unsafe void UsingInUnsafeKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            unsafe
            {
                Gpu.SyncThreads();
                using var guard = new AppendOneGuard { Target = data, Index = t };
                data[t] = x;
            }

            data[t] = data[t] * 10 + 2;
            Gpu.SyncThreads();
        }
    }

    // The body of a branch, with a barrier after the branch
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingInIfKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        if (x > 1)
        {
            Gpu.SyncThreads();
            using var guard = new AppendOneGuard { Target = data, Index = t };
            data[t] = x;
        }

        Gpu.SyncThreads();
        data[t] = data[t] * 10 + 2;
    }

    // The else branch
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingInElseKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        if (x < 1)
        {
            Gpu.SyncThreads();
        }
        else
            checked
            {
                Gpu.SyncThreads();
                using var guard = new AppendOneGuard { Target = data, Index = t };
                data[t] = x;
            }

        Gpu.SyncThreads();
        data[t] = data[t] * 10 + 2;
    }

    // The body of a loop
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingInLoopKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        for (int k = 0; k < 2; k++)
        {
            Gpu.SyncThreads();
            using var guard = new AppendOneGuard { Target = data, Index = t };
            data[t] = x;
        }

        Gpu.SyncThreads();
        data[t] = data[t] * 10 + 2;
    }

    // A label on the declaration
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LabeledUsingKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            Gpu.SyncThreads();
#pragma warning disable CS0164 // Nothing jumps to the label: C# allows no goto to it from the scope it starts
            labeled: using var guard = new AppendOneGuard { Target = data, Index = t };
#pragma warning restore CS0164
            data[t] = x;
        }

        data[t] = data[t] * 10 + 2;
    }

    // The lanes meet again inside the scope, where the continue skips to: the automatic model takes the stack
    [GpuKernel]
    public static void UsingWithReconvergenceKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int n = 0;
        while (true)
        {
            {
                int mask = (int)Warp.ActiveMask();
                n++;
                using var guard = new AppendOneGuard { Target = data, Index = t };
                if (n <= t)
                {
                    continue;
                }

                data[t] = data[t] * 10 + x;
                break;
            }
        }

        data[t] = data[t] * 10 + 2;
    }

    // The operand of a switch that splits
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SwitchOperandKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            switch (x + 1)
            {
                case 4:
                    Gpu.SyncThreads();
                    data[t] = 7;
                    break;
                default:
                    Gpu.SyncThreads();
                    data[t] = 9;
                    break;
            }
        }
    }

    // The same in an unchecked block inside the block
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UncheckedSwitchOperandKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            unchecked
            {
                switch (x + 1)
                {
                    case int.MinValue:
                        Gpu.SyncThreads();
                        data[t] = int.MinValue;
                        break;
                    default:
                        Gpu.SyncThreads();
                        data[t] = 9;
                        break;
                }
            }
        }
    }

    // A parameter that the block changes before and after its barrier, read behind another one
    [GpuDeviceFunction]
    private static int RaiseInBlock(int n)
    {
        checked
        {
            n += 1;
            Gpu.SyncThreads();
            n *= 10;
        }

        Gpu.SyncThreads();
        return n + 1;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParameterAcrossBlockKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        data[t] = RaiseInBlock(x + t);
    }

    // No block: the lanes that the branch separates meet again in the scope of the using declaration
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void MeetInUsingScopeKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int i = 0;
        while (true)
        {
            data[t] = data[t] * 10 + (Warp.ActiveMask() != 0u ? 3 : 0);
            i++;
            using var guard = new AppendOneGuard { Target = data, Index = t };
            if (i <= t)
            {
                continue;
            }

            data[t] = data[t] * 10 + 2;
            break;
        }
    }

    // The state machine cannot run the shuffle between the two resources: the automatic model takes the stack
    [GpuKernel]
    public static void SeveralResourcesKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            data[t] = 4;
            using AppendOneGuard first = new AppendOneGuard { Target = data, Index = t },
                second = new AppendOneGuard { Target = data, Index = Warp.ShuffleSync(0xFFFFFFFFu, t ^ 1, t ^ 1) };
            data[t] = data[t] * 10 + x;
        }

        Gpu.SyncThreads();
        data[t] = data[t] * 10 + 2;
    }

    // As above, after a barrier in a nested block
    [GpuKernel]
    public static void SeveralResourcesAfterBarrierKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        data[t] = 4;
        {
            Gpu.SyncThreads();
            using AppendOneGuard first = new AppendOneGuard { Target = data, Index = t },
                second = new AppendOneGuard { Target = data, Index = Warp.ShuffleSync(0xFFFFFFFFu, t ^ 1, t ^ 1) };
            data[t] = data[t] * 10 + x;
        }

        Gpu.SyncThreads();
        data[t] = data[t] * 10 + 2;
    }

    // The else belongs to the if in front of the statement that declares a variable
    [GpuKernel]
    public static void DeclarationBeforeElseKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int sum = x;
        checked
        {
            Gpu.SyncThreads();
            if (t == 0)
                sum += KeepValue(1, out var kept);
            else
                sum ^= 5;
        }

        data[t] = sum;
    }

    // The statements after the one that declares a variable use it, in a switch section and under a label
    [GpuKernel]
    public static void DeclarationInSectionAndLabelKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int sum = x;
        checked
        {
            Gpu.SyncThreads();
            switch (t)
            {
                case 0:
                    sum += KeepValue(4, out var first);
                    sum += first * 10;
                    break;
                default:
                    sum += KeepValue(5, out var other);
                    sum -= other * 3;
                    break;
            }

            again:
            sum += KeepValue(3, out var step);
            sum += step;
            if (sum < 20)
            {
                goto again;
            }
        }

        data[t] = sum;
    }

    [GpuDeviceFunction]
    public static int KeepValue(int value, out int kept)
    {
        kept = value;
        return value;
    }

    // No split comes before the declaration and nothing after the nested block: the state machine keeps this form
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SeveralResourcesAtTheEndKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        data[t] = 4;
        {
            using AppendOneGuard first = new AppendOneGuard { Target = data, Index = t },
                second = new AppendOneGuard { Target = data, Index = Warp.ShuffleSync(0xFFFFFFFFu, t ^ 1, t ^ 1) };
            data[t] = data[t] * 10 + x;
        }
    }

    // A barrier in the scope of a labeled declaration, which only the stack keeps open
    [GpuKernel]
    public static void BarrierInLabeledScopeKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int other;
        checked
        {
            data[t] = x + t;
#pragma warning disable CS0164 // Nothing jumps to the label: C# allows no goto to it from the scope it starts
            labeled: using var guard = new AppendOneGuard { Target = data, Index = t };
#pragma warning restore CS0164
            Gpu.SyncThreads();
            other = data[t ^ 1];
            Gpu.SyncThreads();
            data[t] = data[t] * 10 + other;
        }

        Gpu.SyncThreads();
        data[t] = data[t] * 10 + 2;
    }

    // A statement that declares a variable, next to a local named _
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LocalNamedUnderscoreKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            Gpu.SyncThreads();
            int _ = 5;
            data[t] = 1;
            data[t] += Copy(x, out var copy);
            data[t] += _ * 100 + copy;
        }
    }

    [GpuDeviceFunction]
    private static int Copy(int value, out int copy)
    {
        copy = value;
        return value;
    }

    [GpuDeviceFunction]
    private static void Store(ref int target, int value) => target = value;

    // An assigned value
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ValueKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            data[t] = x + 1;
        }
    }

    // The index of the assigned element
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void IndexKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            data[(x + 1 + t) & 1] = t;
        }
    }

    // A compound assignment, which is a statement
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CompoundKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            data[t] = x;
            data[t] += x;
        }
    }

    // An increment, which is a statement
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void IncrementKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            y++;
            data[t] = y;
        }
    }

    // The initializer of a local declared in the block
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void InitializerKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            int z = y * 2;
            data[t] = z;
        }
    }

    // An argument of a call
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ArgumentKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            Store(ref data[t], y + 1);
        }
    }

    // An explicit conversion
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConversionKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            data[t] = (byte)x;
        }
    }

    // The condition of an if that splits
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConditionKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            if (x + 1 > 0)
            {
                Gpu.SyncThreads();
                data[t] = 7;
            }
        }
    }

    // The condition of a loop that splits
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LoopConditionKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            for (int k = 0; x + k + 1 > 0 && k < 1; k++)
            {
                Gpu.SyncThreads();
                data[t] = 7;
            }
        }
    }

    // The incrementor of a loop that does not split
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void IncrementorKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            for (int k = 0; k < 1; k++, y++)
            {
                data[t] = k;
            }
        }
    }

    // The element conversion of a loop that splits
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ElementOfSplitLoopKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            foreach (byte item in source)
            {
                Gpu.SyncThreads();
                data[t] = item;
            }
        }
    }

    // The element conversion of a loop that does not split
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ElementOfLoopKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            foreach (byte item in source)
            {
                data[t] = item;
            }
        }
    }

    // The body of a local function declared in the block
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void LocalFunctionKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        int y = x;
        checked
        {
            Gpu.SyncThreads();
            int Next(int value) => value + 1;
            data[t] = Next(x);
        }
    }

    // An unchecked block inside the block
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UncheckedInsideKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            Gpu.SyncThreads();
            unchecked
            {
                Gpu.SyncThreads();
                data[t] = x + 1;
            }
        }
    }

    // The statement after the block
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void AfterBlockKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        checked
        {
            Gpu.SyncThreads();
        }

        data[t] = x + 1;
    }

    // The element conversion of a loop that splits, outside a checked context: .NET saturates
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SaturatingElementKernel(int[] data, float[] source)
    {
        foreach (int item in source)
        {
            Gpu.SyncThreads();
            data[ThreadIndex.X] = item;
        }
    }

    // A constant that C# accepts only in an unchecked context (CS0220)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UncheckedConstantKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        unchecked
        {
            Gpu.SyncThreads();
            data[t] = int.MaxValue + 1;
        }
    }

    // A compound assignment in an unchecked block inside the block
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UncheckedCompoundKernel(int[] data, int[] source, int x)
    {
        int t = ThreadIndex.X;
        data[t] = 1;
        checked
        {
            Gpu.SyncThreads();
            unchecked
            {
                Gpu.SyncThreads();
                data[t] += x;
            }
        }
    }
}
