using Kassyi.Curius.Core;

namespace NativeStackGetterCases
{
    // Getters that are device functions: the stack forms wait in the first one only
    public partial struct WaitingGetters
    {
        public int[] Data;

        public readonly int Block
        {
            [GpuDeviceFunction]
            get
            {
                Gpu.SyncThreads();
                return Data[0];
            }
        }

        public readonly int Grid
        {
            [GpuDeviceFunction]
            get
            {
                Gpu.SyncGrid();
                return Data[0];
            }
        }

        public readonly int Shuffle
        {
            [GpuDeviceFunction]
            get => Warp.ShuffleSync(uint.MaxValue, Data[0], 0);
        }

        public readonly int Mask
        {
            [GpuDeviceFunction]
            get => (int)Warp.ActiveMask();
        }
    }

    public static partial class Kernels
    {
        [GpuKernel]
        public static void BlockBarrierGetterKernel(int[] data) => data[0] = new WaitingGetters { Data = data }.Block;

        [GpuKernel]
        public static void GridBarrierGetterKernel(int[] data) => data[0] = new WaitingGetters { Data = data }.Grid;

        [GpuKernel]
        public static void WarpShuffleGetterKernel(int[] data) => data[0] = new WaitingGetters { Data = data }.Shuffle;

        [GpuKernel]
        public static void ActiveMaskGetterKernel(int[] data) => data[0] = new WaitingGetters { Data = data }.Mask;
    }
}
