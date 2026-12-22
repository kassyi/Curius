using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Analyzers.HostLoop;

public static class EveryTurnKernels
{
    [GpuKernel]
    public static int Measure(int x) => x;

    public static int[] LaunchMeasure(int x) => new int[x];

    public static int Run()
    {
        var total = 0;

        // The condition and the iterator of a for statement run on every turn: two reports
        for (var j = 0; j < LaunchMeasure(2)[0]; j += LaunchMeasure(1)[0])
        {
            total += j;
        }

        // The initializer of an inner for statement runs once for each turn of the outer loop: one report
        while (total < 100)
        {
            for (var q = LaunchMeasure(3)[0]; q < 4; q++)
            {
                total += q;
            }
        }

        // The condition of while and do-while statements runs on every turn: two reports
        while (LaunchMeasure(total)[0] > 0)
        {
            total--;
        }

        do
        {
            total++;
        } while (LaunchMeasure(total)[0] < 3);

        // The collection of a foreach statement inside another loop: one report
        for (var i = 0; i < 2; i++)
        {
            foreach (var v in LaunchMeasure(i))
            {
                total += v;
            }
        }

        return total;
    }
}
