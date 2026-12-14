
namespace Kassyi.Curius.Benchmarks.ComputeBenchmarks;

public static class ComputeBenchmarkRunner
{
    private static readonly Dictionary<string, Func<IComputeBenchmark>> s_benchmarkFactories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            { "sgemm", () => new SgemmBenchmark() },
            { "sha256", () => new Sha256Benchmark() },
            { "bs", () => new BlackScholesBenchmark() },
            { "reduce", () => new ReductionBenchmark() },
            { "mandelbrot", () => new MandelbrotBenchmark() }
        };

    // Kernel micro-benchmarks: launch overhead, FMA throughput, branch divergence and memory bandwidth.
    private static readonly Dictionary<string, Func<IComputeBenchmark>> s_microBenchmarkFactories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            { "empty", () => new EmptyKernelBenchmark() },
            { "fma", () => new MathFmaBenchmark() },
            { "branch", () => new BranchDivergenceBenchmark() },
            { "memcopy", () => new MemoryCopyBenchmark() },
            { "transpose", () => new TransposeBenchmark() }
        };

    public static List<IComputeBenchmark> GetBenchmarksForSuite(string suiteName)
    {
        var benchmarks = new List<IComputeBenchmark>();

        if (suiteName.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var factory in s_benchmarkFactories.Values)
            {
                benchmarks.Add(factory());
            }

            foreach (var factory in s_microBenchmarkFactories.Values)
            {
                benchmarks.Add(factory());
            }
        }
        else if (suiteName.Equals("micro", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var factory in s_microBenchmarkFactories.Values)
            {
                benchmarks.Add(factory());
            }
        }
        else if (s_benchmarkFactories.TryGetValue(suiteName, out var factory))
        {
            benchmarks.Add(factory());
        }
        else if (s_microBenchmarkFactories.TryGetValue(suiteName, out var microFactory))
        {
            benchmarks.Add(microFactory());
        }

        return benchmarks;
    }

    public static BenchmarkStats RunBenchmarkSamples(Action benchmarkAction, int iterations)
    {
        // Warmup
        benchmarkAction();

        var samples = new double[iterations];
        for (var i = 0; i < iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            benchmarkAction();
            sw.Stop();
            samples[i] = sw.Elapsed.TotalMilliseconds;
        }

        return BenchmarkStats.Calculate(samples);
    }

    public static bool TryRunSuite(string suiteName, int iterations = 10, bool jsonOutput = false)
    {
        var logOut = jsonOutput ? Console.Error : Console.Out;
        var results = RunSuite(suiteName, iterations, logOut);
        if (results.Count == 0)
        {
            return false;
        }

        if (jsonOutput)
        {
            ComputeBenchmarkReporter.ReportJson(results, Console.Out);
        }
        else
        {
            ComputeBenchmarkReporter.ReportTable(results, logOut);
        }

        return results.AsStackEnumerable().All(r => r.Success);
    }

    public static List<BenchmarkResult> RunSuite(string suiteName, int iterations, TextWriter logOut)
    {
        var benchmarks = GetBenchmarksForSuite(suiteName);

        if (benchmarks.Count == 0)
        {
            logOut.WriteLine($"No benchmarks found for suite '{suiteName}'. Available: sgemm, sha256, bs, reduce, mandelbrot, micro (empty, fma, branch, memcopy, transpose), all");
            return [];
        }

        PrintSuiteHeader(logOut, benchmarks.Count, iterations);

        var results = new List<BenchmarkResult>(benchmarks.Count);
        foreach (var benchmark in benchmarks)
        {
            results.Add(RunBenchmark(benchmark, iterations, logOut));
        }

        return results;
    }

    public static BenchmarkResult RunBenchmark(IComputeBenchmark benchmark, int iterations, TextWriter logOut)
    {
        logOut.WriteLine($"\n[>>> {benchmark.Name} <<<]");
        logOut.WriteLine("  Initializing...");
        benchmark.Initialize();

        var cpuTime = ExecuteCpuBaseline(benchmark, logOut);

        var errorMessage = "";
        var nativeSuccess = TryExecuteNativeCuda(
            benchmark, iterations, logOut, ref errorMessage, out var nativeStats);
        var curiusSuccess = TryExecuteCurius(benchmark, iterations, logOut, ref errorMessage, out var curiusStats);

        var verified = TryVerifyResults(benchmark, nativeSuccess, curiusSuccess, logOut, ref errorMessage);
        var isSuccess = nativeSuccess && curiusSuccess && verified && string.IsNullOrEmpty(errorMessage);

        var nativeFunc = benchmark.GetNativeFunction();
        var curiusFunc = benchmark.GetCuriusFunction();

        var nativeAttrs = KernelResourceInspector.TryGetAttributes(nativeFunc);
        var curiusAttrs = KernelResourceInspector.TryGetAttributes(curiusFunc);

        var nativeInstCount = KernelResourceInspector.GetInstructionCount(benchmark.NativeKernelName);
        var curiusInstCount = KernelResourceInspector.GetInstructionCount(benchmark.CuriusKernelName);

        if (nativeAttrs.HasValue)
        {
            logOut.WriteLine($"  Native Kernel Resources: Regs={nativeAttrs.Value.NumRegs}, Spill={nativeAttrs.Value.LocalSizeBytes} B, SASS Insts={nativeInstCount}");
        }
        if (curiusAttrs.HasValue)
        {
            logOut.WriteLine($"  Curius CUDA Resources:       Regs={curiusAttrs.Value.NumRegs}, Spill={curiusAttrs.Value.LocalSizeBytes} B, SASS Insts={curiusInstCount}");
        }

        return new BenchmarkResult(
            benchmark.Name,
            cpuTime,
            nativeStats,
            curiusStats,
            isSuccess,
            errorMessage,
            nativeAttrs,
            curiusAttrs,
            nativeInstCount,
            curiusInstCount);
    }

    private static void PrintSuiteHeader(TextWriter logOut, int benchmarkCount, int iterations)
    {
        logOut.WriteLine("========================================");
        logOut.WriteLine(
            $" Curius Compute Benchmark Suite ({benchmarkCount} benchmarks, {iterations} iterations/sample)");
        logOut.WriteLine("========================================");
    }

    private static double ExecuteCpuBaseline(IComputeBenchmark benchmark, TextWriter logOut)
    {
        logOut.WriteLine("  Running CPU Reference Baseline (1 sample)...");
        var swCpu = Stopwatch.StartNew();
        benchmark.RunReferenceCpu();
        swCpu.Stop();
        var cpuTime = swCpu.Elapsed.TotalMilliseconds;
        logOut.WriteLine($"  CPU Reference Time: {cpuTime:F2} ms");
        return cpuTime;
    }

    private static bool TryExecuteNativeCuda(
        IComputeBenchmark benchmark,
        int iterations,
        TextWriter logOut,
        ref string errorMessage,
        out BenchmarkStats stats)
    {
        logOut.WriteLine($"  Running Native CUDA C++ (Warmup + {iterations} iterations)...");
        try
        {
            stats = RunBenchmarkSamples(benchmark.RunNativeCuda, iterations);
            logOut.WriteLine(
                $"  Native CUDA Time: Min={stats.Min:F2} ms | Med={stats.Median:F2} ms | Mean={stats.Mean:F2} ms");
            return true;
        }
        catch (Exception ex)
        {
            logOut.WriteLine($"  Native CUDA Execution Failed: {ex.Message}");
            errorMessage = $"Native CUDA: {ex.Message}";
            stats = default;
            return false;
        }
    }

    private static bool TryExecuteCurius(
        IComputeBenchmark benchmark, int iterations, TextWriter logOut, ref string errorMessage,
        out BenchmarkStats stats)
    {
        logOut.WriteLine($"  Running Curius CUDA Transpiled (Warmup + {iterations} iterations)...");
        try
        {
            stats = RunBenchmarkSamples(benchmark.RunCurius, iterations);
            logOut.WriteLine(
                $"  Curius CUDA Time:     Min={stats.Min:F2} ms | Med={stats.Median:F2} ms | Mean={stats.Mean:F2} ms");
            return true;
        }
        catch (Exception ex)
        {
            logOut.WriteLine($"  Curius CUDA Execution Failed: {ex.Message}");
            errorMessage = string.IsNullOrEmpty(errorMessage) ? ex.Message : $"{errorMessage} | Curius: {ex.Message}";
            stats = default;
            return false;
        }
    }

    private static bool TryVerifyResults(IComputeBenchmark benchmark, bool nativeSuccess, bool curiusSuccess,
        TextWriter logOut, ref string errorMessage)
    {
        if (!nativeSuccess || !curiusSuccess)
        {
            logOut.WriteLine("  Verification: SKIPPED (due to execution failure)");
            return false;
        }

        logOut.Write("  Verifying Correctness (CPU == Curius == Native)... ");
        try
        {
            benchmark.Verify();
            logOut.WriteLine("PASS");
            return true;
        }
        catch (Exception ex)
        {
            logOut.WriteLine($"FAIL - {ex.Message}");
            errorMessage = ex.Message;
            return false;
        }
    }
}
