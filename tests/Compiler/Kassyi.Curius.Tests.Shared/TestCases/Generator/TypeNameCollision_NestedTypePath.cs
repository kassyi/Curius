extern alias X;
using Kassyi.Curius.Core;
namespace N.O { public struct I { public long V; } }
namespace CollisionRun
{
    public static partial class NestedPathKernels
    {
        [GpuKernel]
        public static void NestedPathKernel(long[] o)
        {
            var a = new N.O.I { V = 1L << 40 };
            var b = new X::N.O.I { V = 7 };
            o[ThreadIndex.X] = a.V + b.V;
        }
    }
}
