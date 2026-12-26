using Kassyi.Curius.Core;
namespace N { public struct T { public long V; } }
namespace CollisionRun
{
    public static partial class UnaliasedKernels
    {
        [GpuKernel]
        public static void UnaliasedKernel(long[] o)
        {
            var a = new N.T { V = 5 };
            o[ThreadIndex.X] = a.V;
        }
    }
}
