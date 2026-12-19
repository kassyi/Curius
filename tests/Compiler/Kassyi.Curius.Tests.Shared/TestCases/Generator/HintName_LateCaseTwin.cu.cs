using Kassyi.Curius.Core;
// A twin of N1.K, whose namespace and class differ only in case, that the IDE adds in a later run of the generator
namespace n1
{
    public static partial class k
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(int[] data) { data[ThreadIndex.X] = 3; }
    }
}
