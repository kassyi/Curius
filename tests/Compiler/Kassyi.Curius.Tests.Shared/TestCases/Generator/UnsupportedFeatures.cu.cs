// ReSharper disable All
using Kassyi.Curius.Core;
namespace TestSpace
{
    public class ManagedClass {}

    public static partial class ErrorKernels
    {
        [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
        public static int NonVoidReturnKernel()
        {
            return 1;
        }

        [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
        public static void ManagedParamKernel(ManagedClass obj)
        {
        }
    }
}
