extern alias X;
using Kassyi.Curius.Core;
namespace N
{
    public struct T { public long V; }
    public struct G<U> { public U V; public long W; }
    public static partial class F { [GpuDeviceFunction] public static int Next(int i) => i + 1234; }
}
namespace CollisionRun
{
    public static partial class RecordedOrdinalKernels
    {
        [GpuKernel]
        public static void RecordedOrdinalKernel(long[] o)
        {
            var a = new N.T { V = 1L << 40 };
            var b = new N.G<int> { V = 3, W = 1L << 42 };
            int c = X::N.F.Use(new X::N.T { V = 7 }, new X::N.G<int> { V = 4 });
            o[ThreadIndex.X] = a.V + b.V + b.W + c + N.F.Next(1) + X::N.F.Next(1);
        }
    }
}
