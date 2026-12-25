using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Layout;

public static partial class UnalignedReferenceForEachKernels
{
    // In this file, as the snapshot of the kernel sees a function of another file as one of a referenced assembly
    [GpuDeviceFunction]
    private static void AddTo(ref int target, int value) => target += value;

    [GpuKernel]
    public static void ForEachKernel(RefPacked[] d)
    {
        foreach (ref int element in d[ThreadIndex.X].Cells)
        {
            element += 1;
            AddTo(ref element, 10);
        }
    }
}
