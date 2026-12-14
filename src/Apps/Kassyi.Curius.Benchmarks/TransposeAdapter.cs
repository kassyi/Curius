using Kassyi.Curius.Benchmarks.ComputeBenchmarks;

namespace Kassyi.Curius.Benchmarks;

public class TransposeAdapter : ComputeBenchmarkAdapter
{
    protected override IComputeBenchmark Create() => new TransposeBenchmark();
}
