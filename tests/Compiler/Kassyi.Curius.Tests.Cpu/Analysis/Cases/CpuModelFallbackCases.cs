using Kassyi.Curius.Core;

namespace CpuModelFallbackCases;

[SkipSnapshotConsistency("Input for CpuModelChoiceTests")]
public static partial class CpuModelFallbackKernels
{
    // The grid barrier in the struct member keeps the kernel off stacks on both paths; SharedWait could run on them
    [GpuKernel]
    public static void StructMemberSplitKernel(int[] data)
    {
        var waiter = new Waiter(data[ThreadIndex.X]);
        data[ThreadIndex.X] = SharedWait(waiter.Value);
    }

    // Reaches SharedWait too, and nothing keeps this kernel off stacks
    [GpuKernel]
    public static void PlainKernel(int[] data)
    {
        data[ThreadIndex.X] = SharedWait(data[ThreadIndex.X]);
    }

    [GpuDeviceFunction]
    public static int SharedWait(int value)
    {
        Gpu.SyncThreads();
        return value + 1;
    }

    private struct Waiter
    {
        public int Value;

        public Waiter(int value)
        {
            Gpu.SyncGrid();
            Value = value;
        }
    }
}
