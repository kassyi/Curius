extern alias X;
extern alias Y;
using Kassyi.Curius.Core;
namespace CollisionRun
{
    public static partial class PlainPairKernels
    {
        [GpuKernel]
        public static void PlainPairKernel(int[] o)
        {
            var a = new X::N.T { V = 1 };
            var b = new Y::N.T { V = 2 };
            o[ThreadIndex.X] = a.V + b.V;
        }
    }
}
