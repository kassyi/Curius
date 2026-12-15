using Kassyi.Curius.Benchmarks.ComputeBenchmarks;

namespace Kassyi.Curius.Benchmarks;

public class EmptyKernelAdapter : ComputeBenchmarkAdapter
{
    protected override IComputeBenchmark Create() => new EmptyKernelBenchmark();
}
