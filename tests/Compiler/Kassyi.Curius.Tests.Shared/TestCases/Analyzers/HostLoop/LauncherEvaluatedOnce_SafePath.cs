using Kassyi.Curius.Core;
using System;

namespace Kassyi.Curius.Tests.Shared.Analyzers.HostLoop;

public static class OnceKernels
{
    [GpuKernel]
    public static int Measure(int x) => x;

    public static int[] LaunchMeasure(int x) => new int[x];

    public static int Run()
    {
        var total = 0;

        // The initializer of a for statement, with a declaration or an assignment, runs once
        for (var j = LaunchMeasure(1)[0]; j < 3; j++)
        {
            total += j;
        }

        int k;
        for (k = LaunchMeasure(2)[0]; k < 3; k++)
        {
            total += k;
        }

        // The collection of a foreach statement runs once
        foreach (var v in LaunchMeasure(3))
        {
            total += v;
        }

        foreach (var (a, b) in new[] { (LaunchMeasure(4)[0], 1) })
        {
            total += a + b;
        }

        // A lambda or a local function in the loop is not run by the loop
        for (var i = 0; i < 3; i++)
        {
            Func<int[]> make = () => LaunchMeasure(i);
            int[] Local() => LaunchMeasure(i);
        }

        return total;
    }
}
