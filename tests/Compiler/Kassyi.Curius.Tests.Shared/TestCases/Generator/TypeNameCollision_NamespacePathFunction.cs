extern alias X;
using Kassyi.Curius.Core;
namespace N
{
    public static partial class O
    {
        public static partial class F { [GpuDeviceFunction] public static int Next(int i) => i + 100; }
    }
}
namespace CollisionRun
{
    public static partial class ExportedPathKernels
    {
        [GpuKernel]
        public static void ExportedPathKernel(int[] o)
        {
            o[ThreadIndex.X] = N.O.F.Next(1) + X::N.O.F.Next(1);
        }
    }
}
