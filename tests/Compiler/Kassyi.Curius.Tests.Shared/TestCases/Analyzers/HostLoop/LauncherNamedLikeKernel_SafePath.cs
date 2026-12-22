using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Analyzers.HostLoop;

public static class UserLauncherKernels
{
    [GpuKernel]
    public static int Scale(int x) => x;

    [GpuKernel]
    public static void Fill(int[] data, int value) { }

    // No kernel named Rocket: a user method that starts with the prefix is not a generated launcher
    public static int[] LaunchRocket(int size) => new int[size];

    // A kernel named Scale exists, but this method returns another element type and takes another parameter
    public static long[] LaunchScale(string text) => new long[text.Length];

    // The element type matches the kernel, the parameter does not
    public static int[] LaunchScale(string text, int extra) => new int[extra];

    // A kernel named Fill returns void, so no array comes back from its launcher
    public static int[] LaunchFill(int[] data, int value) => data;

    // Name, return type and parameters match a method, but that method is not a kernel
    public static int Plain(int x) => x;

    public static int[] LaunchPlain(int x) => new int[x];

    private static int[] Launcher(int size) => new int[size];

    public static void Run()
    {
        for (var i = 1; i < 4; i++)
        {
            var a = LaunchRocket(i);
            var b = LaunchScale("text");
            var c = LaunchScale("text", i);
            var d = LaunchFill(new int[i], i);
            var e = Launcher(i);
            var f = WithoutKernels.LaunchScale(i);
            var g = LaunchPlain(i);
        }
    }
}

// A class without kernels has no generated launchers, whatever the other classes have
public static class WithoutKernels
{
    public static int[] LaunchScale(int size) => new int[size];
}
