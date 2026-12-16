// ReSharper disable All
using Kassyi.Curius.Core;
namespace TestSpace
{
    public static partial class ErrorSpecKernel
    {
        [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
        public static int BadKernel()
        {
            string s = "hello";
            object obj = new object();
            return 0;
        }
    }
}
