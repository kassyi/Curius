extern alias X;
extern alias Y;
using Kassyi.Curius.Core;
namespace N { public struct T { public long V; } }
namespace CollisionRun
{
    public static partial class OrderKernels
    {
        [GpuKernel]
        public static void OrderKernel(long[] o)
        {
            var a = new N.T { V = 1L << 40 };
            var b = new X::N.T { V = 7 };
            o[ThreadIndex.X] = a.V + b.V;
        }
    }
}
