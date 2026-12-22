using Kassyi.Curius.Core;
using System;
using static Kassyi.Curius.Tests.Shared.Analyzers.HostLoop.LauncherKernels;
using Alias = Kassyi.Curius.Tests.Shared.Analyzers.HostLoop.LauncherKernels;

namespace Kassyi.Curius.Tests.Shared.Analyzers.HostLoop;

// The stubs stand in for the launchers that the generator writes
public static class LauncherKernels
{
    [GpuKernel]
    public static int ValueKernel(int x) => x;

    // A kernel whose name starts with the prefix: its launcher is LaunchLaunchPad
    [GpuKernel]
    public static int LaunchPad(int x) => x;

    [GpuKernel]
    public static void Rewrite(int[] data, int x) { }

    public static int[] LaunchValueKernel(int x) => new int[x];

    public static int[] LaunchLaunchPad(int x) => new int[x];
}

public static class LauncherHost
{
    public static void Run()
    {
        for (var i = 1; i < 4; i++)
        {
            var viaType = LauncherKernels.LaunchValueKernel(i);
            var viaUsingStatic = LaunchValueKernel(i);
            var viaAlias = Alias.LaunchValueKernel(i);
            var viaLaunchPad = LauncherKernels.LaunchLaunchPad(i);
        }

        var j = 0;
        while (j++ < 3)
        {
            var inWhile = LaunchValueKernel(j);
        }

        do
        {
            var inDo = LaunchValueKernel(j);
        } while (j-- > 0);

        foreach (var item in new[] { 1, 2 })
        {
            var inForeach = LaunchValueKernel(item);
        }
    }
}
