using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Layout;

public static partial class UnalignedReferenceForEachKernels
{
    [GpuKernel]
    public static void ForEachKernel(RefPacked[] d)
    {
        foreach (ref int element in d[ThreadIndex.X].Cells)
        {
            element += 1;
            UnalignedReferenceKernels.AddTo(ref element, 10);
        }
    }
}
