using Kassyi.Curius.Benchmarks.ComputeBenchmarks;

namespace Kassyi.Curius.Benchmarks;

public class MandelbrotAdapter : ComputeBenchmarkAdapter
{
    protected override IComputeBenchmark Create() => new MandelbrotBenchmark();
}
