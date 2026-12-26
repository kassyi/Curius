extern alias X;
using Kassyi.Curius.Core;
namespace N { public static partial class F { [GpuDeviceFunction] public static int Next(int i) => i + 1234; } }
namespace CollisionRun
{
    public static partial class NumberedFunctionKernels
    {
        [GpuKernel]
        public static void NumberedFunctionKernel(int[] o)
        {
            o[ThreadIndex.X] = N.F.Next(1) + X::N.F.Next(1);
        }
    }
}
