using Kassyi.Curius.Core;

namespace N
{
    public struct T { public int V; }
    public struct O { public int A; public struct I { public int V; } }
    public struct G<U> { public U V; }

    public static class LibraryFunctions
    {
        [GpuDeviceFunction]
        public static int Use(T t, O.I i, G<int> g) => t.V + i.V + g.V;
    }
}
