using ExtensionBlockSuspendingCase;
using Kassyi.Curius.Core;

namespace ExtensionBlockSuspendingImportCase;

public static partial class ImportKernels
{
    [GpuKernel]
    public static void ImportKernel(int[] data)
    {
        int t = ThreadIndex.X;
        data[t] = int.SyncAdd(data[t]);
    }
}
