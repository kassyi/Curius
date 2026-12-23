using Kassyi.Curius.Core;

namespace FrameUnholdableDeconstruction;

// A stack kernel that reaches Warp.ActiveMask() and assigns a deconstruction whose first target a call selects by
// reference. The analyzer tests replace the value "Suspender(a)" with the form under test
public static partial class Kernels
{
    [GpuDeviceFunction]
    private static int Suspender(int[] cells)
    {
        Gpu.SyncThreads();
        return cells[0];
    }

    [GpuDeviceFunction]
    private static ref int Slot(int[] cells, int i) => ref cells[i];

    [GpuKernel]
    public static void Pick(int[] a, int[] b)
    {
        if (Warp.ActiveMask() == 0u) { return; }
        int x;
        (Slot(b, ThreadIndex.X), x) = (Suspender(a), 1);
        b[ThreadIndex.X] += x;
    }
}
