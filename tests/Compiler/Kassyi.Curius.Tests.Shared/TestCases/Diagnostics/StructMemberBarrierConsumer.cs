using Kassyi.Curius.Core;
using StructMemberBarrierLibrary;

namespace StructMemberBarrierConsumer;

public static partial class ConsumerKernels
{
    // Reported at each call that waits, and not at Doubled
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void StateMachineKernel(int[] output, LibSlot slot)
    {
        output[0] = slot.Neighbor;
        output[1] = slot.Forwarded;
        output[2] = (int)slot;
        output[3] = slot.Doubled;
    }

    // Calls no member that waits: not reported
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void StateMachineWithoutWaitKernel(int[] output, LibSlot slot)
    {
        Gpu.SyncThreads();
        output[0] = slot.Doubled;
    }

    // Moves to stacks where they are available
    [GpuKernel]
    public static void AutoKernel(int[] output, LibSlot slot) => output[0] = slot.Forwarded;
}
