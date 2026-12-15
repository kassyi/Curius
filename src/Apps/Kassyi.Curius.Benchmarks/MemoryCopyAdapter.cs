using Kassyi.Curius.Benchmarks.ComputeBenchmarks;

namespace Kassyi.Curius.Benchmarks;

public class MemoryCopyAdapter : ComputeBenchmarkAdapter
{
    protected override IComputeBenchmark Create() => new MemoryCopyBenchmark();
}
