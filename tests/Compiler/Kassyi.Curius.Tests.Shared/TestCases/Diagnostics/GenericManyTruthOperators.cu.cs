using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct ManyA<T>
{
    public T Inner;
}

public struct ManyB<T>
{
    public T Inner;
}

public struct ManyC<T>
{
    public T Inner;
}

public struct ManyFlag<T>
{
    public int N;

    public static bool operator true(ManyFlag<T> f) => f.N > 0;

    public static bool operator false(ManyFlag<T> f) => f.N <= 0;
}

public static partial class ManyTruthOperatorKernels
{
    // Every type argument is finite and no operator tests another: the number of them is no expansion
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ManyConditionsKernel(int[] d)
    {
        if (new ManyFlag<ManyA<ManyA<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyC<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyC<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyC<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyB<ManyC<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyC<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyC<ManyC<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyC<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyA<ManyC<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyC<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyB<ManyC<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyC<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyB<ManyC<ManyC<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyC<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyA<ManyC<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyB<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyB<ManyA<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyB<ManyA<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyB<ManyB<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyB<ManyB<ManyB<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyB<ManyB<ManyC<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyC<ManyB<ManyC<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
        if (new ManyFlag<ManyA<ManyA<ManyA<ManyA<int>>>>> { N = d[0] }) { d[1]++; }
    }
}
