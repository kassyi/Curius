using Kassyi.Curius.Core;
namespace N.O
{
    public struct I { public int V; }
    public static class F
    {
        [GpuDeviceFunction] public static int Read(I i) => i.V;
        [GpuDeviceFunction] public static int Next(int i) => i + 1;
    }
}
