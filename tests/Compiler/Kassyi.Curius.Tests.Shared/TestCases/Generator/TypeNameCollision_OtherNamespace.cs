extern alias X;
using Kassyi.Curius.Core;
namespace M { public struct T { public long V; } }
namespace CollisionRun
{
    public static partial class PlainKernels
    {
        [GpuKernel]
        public static void PlainKernel(long[] o)
        {
            var a = new M.T { V = 1L << 40 };
            var b = new X::N.T { V = 7 };
            o[ThreadIndex.X] = a.V + b.V;
        }
    }
}
