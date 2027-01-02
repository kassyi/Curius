using Kassyi.Curius.Core;

namespace StructMemberBarrierTest;

public partial struct Slot
{
    public int[] Shared;
    public int Thread;

    public readonly int Neighbor
    {
        [GpuDeviceFunction]
        get
        {
            Shared[Thread] = Thread;
            Gpu.SyncThreads();
            return Shared[(Thread + 1) & 31];
        }
    }

    [GpuDeviceFunction]
    public static implicit operator int(Slot slot)
    {
        Gpu.SyncThreads();
        return slot.Thread;
    }

    [GpuDeviceFunction]
    public static bool operator true(Slot slot)
    {
        Gpu.SyncThreads();
        return slot.Thread > 0;
    }

    [GpuDeviceFunction]
    public static bool operator false(Slot slot) => slot.Thread <= 0;
}

public static partial class StructMemberBarrierKernels
{
    // Reported at each call: the state machine cannot wait in the member
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void StateMachineKernel(int[] output, Slot slot)
    {
        output[0] = slot.Neighbor;
        int converted = slot;
        output[1] = slot ? converted : 2;
    }

    // Calls no member that waits: not reported
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void StateMachineWithoutMemberKernel(int[] output, Slot slot)
    {
        Gpu.SyncThreads();
        output[0] = slot.Thread;
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void StackKernel(int[] output, Slot slot) => output[0] = slot.Neighbor;

    // Moves to stacks where they are available
    [GpuKernel]
    public static void AutoKernel(int[] output, Slot slot) => output[0] = slot.Neighbor;
}
