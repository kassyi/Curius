namespace Kassyi.Curius.Benchmarks.ComputeBenchmarks;

public sealed record BenchmarkResult(
    string Name,
    double CpuMeanMs,
    BenchmarkStats NativeStats,
    BenchmarkStats CuriusStats,
    bool Success,
    string ErrorMessage = "",
    GpuKernelLoader.KernelResourceAttributes? NativeAttributes = null,
    GpuKernelLoader.KernelResourceAttributes? CuriusAttributes = null,
    int NativeInstructionCount = -1,
    int CuriusInstructionCount = -1);
