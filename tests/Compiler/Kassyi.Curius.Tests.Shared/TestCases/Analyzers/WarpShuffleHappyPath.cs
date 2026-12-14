using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public class WarpShuffleHappyPath
{
    [GpuKernel]
    public static void KernelMethod()
    {
        int val = Warp.ShuffleDownSync(0xFFFFFFFF, 1, 1);
        
        void LocalFunc()
        {
            int val2 = Warp.ShuffleDownSync(0xFFFFFFFF, 1, 1);
        }
    }

    [GpuDeviceFunction]
    public static void DeviceMethod()
    {
        int val = Warp.ShuffleDownSync(0xFFFFFFFF, 1, 1);
    }
}
