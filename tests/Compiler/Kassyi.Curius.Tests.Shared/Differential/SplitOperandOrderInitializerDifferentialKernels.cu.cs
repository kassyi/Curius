#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct whose constructors write the log of the thread.</summary>
public struct InitializerOrderLogged
{
    public int Other;
    public int Value;

    public InitializerOrderLogged(int[] log, int i)
    {
        log[i] = (log[i] * 10) + 1;
        Other = 4;
        Value = 0;
    }

    public InitializerOrderLogged(int[] log, int i, int other)
        : this(log, i)
    {
        Other = other;
    }
}

/// <summary>A ref struct of numbers whose constructor writes the log of the thread.</summary>
public ref struct InitializerOrderNumbers
{
    public int Other;
    public int Value;

    public InitializerOrderNumbers(int[] log, int i)
    {
        log[i] = (log[i] * 10) + 1;
        Other = 4;
        Value = 0;
    }
}

/// <summary>
/// Object initializers and <c>with</c> expressions whose values hold a split, on the state machine: a frame holds the
/// constructed value, or the copy of the operand, across the split. The log of a thread has one digit per call, in the
/// order the calls ran.
/// </summary>
public static partial class SplitOperandOrderInitializerDifferentialKernels
{
    [GpuDeviceFunction]
    public static int Log(int[] log, int i)
    {
        log[i] = (log[i] * 10) + 1;
        return 1;
    }

    [GpuDeviceFunction]
    public static int Wait(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = (log[i] * 10) + 2;
        return 7;
    }

    [GpuDeviceFunction]
    public static InitializerOrderLogged Make(int[] log, int i) => new InitializerOrderLogged(log, i);

    [GpuDeviceFunction]
    public static int Total(InitializerOrderLogged value) => value.Other + value.Value;

    [GpuDeviceFunction]
    public static void AddTo(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static int ChangeThenWait(ref InitializerOrderLogged value, int[] log, int i)
    {
        value.Other = 50;
        return Wait(log, i);
    }

    // A read of the mask puts a kernel on stacks on the passes that split the statement
    [GpuKernel]
    public static void RefStructWithTheMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = ThreadIndex.X;
        var made = new InitializerOrderNumbers(log, i) { Value = Wait(log, i) };
        result[i] = made.Other + made.Value;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void RefStructConstructorKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = new InitializerOrderNumbers(log, i) { Value = Wait(log, i) }.Value + 4;
    }

    // The constructor (1), then the split (2)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i) { Value = Wait(log, i) });
    }

    // The type of the creation comes from its target
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void TargetTypedConstructorKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        InitializerOrderLogged made = new(log, i) { Value = Wait(log, i) };
        result[i] = Total(made);
    }

    // The type of the creation comes from the parameter
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void TargetTypedConstructorArgumentKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new(log, i) { Value = Wait(log, i) });
    }

    // An argument (1), the constructor (1), the split (2)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorArgumentsKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i, Log(log, i)) { Value = Wait(log, i) });
    }

    // A split in an argument (2), the constructor (1), a split in the initializer (2)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorArgumentWaitsKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i, Wait(log, i)) { Value = Wait(log, i) });
    }

    // The constructor (1), an earlier value (1), the split (2)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorEarlierValueKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i) { Other = Log(log, i), Value = Wait(log, i) });
    }

    // The constructor (1), the split (2), a later value (1)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorLaterValueKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i) { Value = Wait(log, i), Other = Log(log, i) });
    }

    // The constructor (1), both splits (2)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorTwoWaitsKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i) { Other = Wait(log, i), Value = Wait(log, i) });
    }

    // The split runs on one branch of a conditional
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorConditionalWaitKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i) { Value = i >= 0 ? Wait(log, i) : 3 });
    }

    // The index of the target (1) comes before the constructor (1)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorAfterTargetKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[(Log(log, i) - 1) + i] = Total(new InitializerOrderLogged(log, i) { Value = Wait(log, i) });
    }

    // The condition of a loop evaluates the creation again each time
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConstructorInLoopConditionKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        for (int k = 0; k < 2 && Total(new InitializerOrderLogged(log, i) { Value = Wait(log, i) }) > 0; k++)
        {
            result[i]++;
        }
    }

    // The outer creation holds one whose initializer splits
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NestedConstructorKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i)
        {
            Value = Total(new InitializerOrderLogged(log, i) { Value = Wait(log, i) })
        });
    }

    // The operand of with (1), then the split (2)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void WithKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(Make(log, i) with { Value = Wait(log, i) });
    }

    // The operand (1), an earlier value (1), the split (2)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void WithEarlierValueKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(Make(log, i) with { Other = Log(log, i), Value = Wait(log, i) });
    }

    // The first with is the operand of the second
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void WithChainKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(Make(log, i) with { Value = Wait(log, i) } with { Other = Wait(log, i) });
    }

    // with copies the local before the value changes it
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void WithLocalChangedByTheValueKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        var local = new InitializerOrderLogged { Other = 1 };
        result[i] = Total(local with { Value = ChangeThenWait(ref local, log, i) });
    }

    // The condition of a loop evaluates the with again each time
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void WithInLoopConditionKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        for (int k = 0; k < 2 && Total(Make(log, i) with { Value = Wait(log, i) }) > 0; k++)
        {
            result[i]++;
        }
    }

    // The conditional selects the same element again after the split
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ConditionalReferenceArgumentKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        AddTo(ref (i >= 0 ? ref result[i] : ref log[i]), Wait(log, i));
    }

    // A cooperative kernel runs on the state machine of the native path whatever the model is
    [GpuKernel(Cooperative = true)]
    public static void CooperativeConstructorKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(new InitializerOrderLogged(log, i) { Other = Log(log, i), Value = Wait(log, i) });
    }

    [GpuKernel(Cooperative = true)]
    public static void CooperativeWithKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = Total(Make(log, i) with { Other = Log(log, i), Value = Wait(log, i) });
    }
}
