using Kassyi.Curius.Benchmarks.ComputeBenchmarks;

namespace Kassyi.Curius.Benchmarks;

public class BranchDivergenceAdapter : ComputeBenchmarkAdapter
{
    protected override IComputeBenchmark Create() => new BranchDivergenceBenchmark();
}
