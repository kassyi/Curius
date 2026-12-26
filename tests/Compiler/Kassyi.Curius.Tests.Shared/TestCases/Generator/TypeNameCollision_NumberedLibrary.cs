using Kassyi.Curius.Core;
namespace N
{
    public struct T { public int V; }
    public struct G<U> { public U V; }
    public static partial class F
    {
        [GpuDeviceFunction] public static int Next(int i) => i + 5678;
        [GpuDeviceFunction] public static int Use(T t, G<int> g) => t.V + g.V;
    }
}
