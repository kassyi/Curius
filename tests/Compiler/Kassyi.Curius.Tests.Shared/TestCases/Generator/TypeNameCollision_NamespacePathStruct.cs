extern alias X;
using Kassyi.Curius.Core;
namespace N { public struct O { public long A; public struct I { public long V; } } }
namespace CollisionRun
{
    public static partial class ExportedPathKernels
    {
        [GpuKernel]
        public static void ExportedPathKernel(long[] o)
        {
            var a = new N.O.I { V = 1L << 40 };
            var b = new X::N.O.I { V = 7 };
            o[ThreadIndex.X] = a.V + X::N.O.F.Read(b);
        }
    }
}
