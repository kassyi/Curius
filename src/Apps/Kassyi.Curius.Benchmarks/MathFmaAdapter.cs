using Kassyi.Curius.Benchmarks.ComputeBenchmarks;

namespace Kassyi.Curius.Benchmarks;

public class MathFmaAdapter : ComputeBenchmarkAdapter
{
    protected override IComputeBenchmark Create() => new MathFmaBenchmark();
}
