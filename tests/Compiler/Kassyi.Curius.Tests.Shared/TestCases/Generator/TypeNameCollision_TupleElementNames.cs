using Kassyi.Curius.Core;
namespace CollisionRun
{
    public struct G<U> { public U V; public struct Nested { public U W; } }
    public struct Holder { public G<(int A, int B)> F; }
    public static partial class TupleKernels
    {
        [GpuDeviceFunction]
        public static int Read(G<(int X, int Y)> g) => g.V.X;

        [GpuKernel]
        public static void TupleKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var h = new Holder { F = new G<(int A, int B)> { V = (t, 1) } };
            var b = new G<(int C, int D)> { V = (2, t) };
            var c = new G<(int, int)> { V = (3, 4) };
            var d = new G<((int A, int B) P, int Q)>.Nested { W = ((t, 1), 2) };
            var e = new G<((int, int), int)>.Nested { W = ((3, t), 4) };
            o[t] = Read(h.F) + b.V.D + c.V.Item1 + d.W.P.A + e.W.Item1.Item2;
        }
    }
}
