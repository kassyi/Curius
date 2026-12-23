using Kassyi.Curius.Core;

namespace CpuModelMixedCases
{
    // One kernel on each CPU model in one native module
    public static partial class StackKernels
    {
        [GpuKernel(CpuExecutionModel.Stack)]
        [SkipSnapshotConsistency("Input for NativeStacksLineTests")]
        public static void StackKernel(int[] data)
        {
            Gpu.SyncThreads();
            data[ThreadIndex.X] += 1;
        }
    }

    public static partial class MachineKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Input for NativeStacksLineTests")]
        public static void MachineKernel(int[] data)
        {
            Gpu.SyncThreads();
            data[ThreadIndex.X] += 2;
        }
    }
}
