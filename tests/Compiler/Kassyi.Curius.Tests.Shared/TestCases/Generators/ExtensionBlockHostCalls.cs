using Kassyi.Curius.Core;

namespace ExtensionBlockHostCallCase;

public struct Vec
{
    public int X;
}

public static partial class VecExt
{
    extension(Vec v)
    {
        public int Doubled() => v.X * 2;
    }

    extension(int)
    {
        public static int One() => 1;
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void Run(Vec[] a, int[] o)
    {
        o[0] = a[0].Doubled() + int.One();
    }
}
