extern alias X;
using Kassyi.Curius.Core;
namespace N
{
    public struct T { public long V; }
    public struct O { public long A; public struct I { public long V; } }
    public struct G<U> { public U V; public long W; }
}

namespace CollisionRun
{
    public static partial class CollisionKernels
    {
        [GpuKernel]
        public static void CollisionKernel(long[] o)
        {
            int t = ThreadIndex.X;
            var a = new N.T { V = 1L << 40 };
            var b = new X::N.T { V = 7 };
            var c = new N.O.I { V = 1L << 41 };
            var d = new X::N.O.I { V = 9 };
            var e = new N.G<int> { V = 3, W = 1L << 42 };
            var f = new X::N.G<int> { V = 4 };
            o[t] = a.V + b.V + c.V + d.V + e.V + e.W + f.V;
        }
    }

    public static class Runner
    {
        public static void Go(long[] o) => CollisionKernels.LaunchCollisionKernel(o, blockDimX: 1);
    }
}
