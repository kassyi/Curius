using System.Text.Json;

namespace Kassyi.Curius.Benchmarks.ComputeBenchmarks;

public static class ComputeBenchmarkReporter
{
    public static void ReportJson(List<BenchmarkResult> results, TextWriter logOut)
    {
        var json = JsonSerializer.Serialize(results,
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
        );
        logOut.WriteLine(json);
    }

    public static void ReportTable(List<BenchmarkResult> results, TextWriter logOut)
    {
        logOut.WriteLine("\n");
        logOut.WriteLine("===================================================");
        logOut.WriteLine("BENCHMARK EXECUTION TIME & SPEEDUP SUMMARY");
        logOut.WriteLine("===================================================");
        logOut.WriteLine(string.Format("{0,-26} | {1,8} | {2,11} | {3,9} | {4,7} | {5,7}",
            "Benchmark", "CPU (ms)", "Native (ms)", "Curius (ms)", "Ratio", "Speedup"));
        logOut.WriteLine(new string('-', 80));

        foreach (var r in results)
        {
            var name = FormatName(r.Name);
            if (r.Success)
            {
                var ratio = r.NativeStats.Mean > 0 ? r.CuriusStats.Mean / r.NativeStats.Mean : 1.0;
                var speedup = r.CuriusStats.Mean > 0 ? r.CpuMeanMs / r.CuriusStats.Mean : 1.0;
                logOut.WriteLine(string.Format("{0,-26} | {1,8:F2} | {2,8:F2} ms | {3,6:F2} ms | {4,6:F2}x | {5,6:F1}x",
                    name, r.CpuMeanMs, r.NativeStats.Mean, r.CuriusStats.Mean, ratio, speedup));
            }
            else
            {
                logOut.WriteLine(string.Format("{0,-26} | {1,8:F2} | {2,11} | {3,9} | {4,7} | {5,7}",
                    name, r.CpuMeanMs, "FAIL", "FAIL", "N/A", "N/A"));
            }
        }
        logOut.WriteLine("===================================================");

        logOut.WriteLine("\n");
        logOut.WriteLine("===================================================");
        logOut.WriteLine("KERNEL HARDWARE RESOURCES & INSTRUCTION SUMMARY");
        logOut.WriteLine("===================================================");
        logOut.WriteLine(string.Format("{0,-26} | {1,13} | {2,15} | {3,15}",
            "Benchmark", "Regs (Nat/Curius)", "Spill (Nat/Curius)", "SASS (Nat/Curius)"));
        logOut.WriteLine(new string('-', 80));

        foreach (var r in results)
        {
            var name = FormatName(r.Name);
            var nativeRegs = r.NativeAttributes.HasValue ? r.NativeAttributes.Value.NumRegs.ToString() : "-";
            var curiusRegs = r.CuriusAttributes.HasValue ? r.CuriusAttributes.Value.NumRegs.ToString() : "-";
            var regsStr = $"{nativeRegs} / {curiusRegs}";

            var nativeSpill = r.NativeAttributes.HasValue ? r.NativeAttributes.Value.LocalSizeBytes.ToString() : "-";
            var curiusSpill = r.CuriusAttributes.HasValue ? r.CuriusAttributes.Value.LocalSizeBytes.ToString() : "-";
            var spillStr = $"{nativeSpill} / {curiusSpill} B";

            var nativeInst = r.NativeInstructionCount >= 0 ? r.NativeInstructionCount.ToString() : "-";
            var curiusInst = r.CuriusInstructionCount >= 0 ? r.CuriusInstructionCount.ToString() : "-";
            var instStr = $"{nativeInst} / {curiusInst}";

            logOut.WriteLine(string.Format("{0,-26} | {1,13} | {2,15} | {3,15}",
                name, regsStr, spillStr, instStr));
        }
        logOut.WriteLine("================================================================================");
    }

    private static string FormatName(string name)
    {
        const string Prefix = "Compression Function ";
        var span = name.AsSpan();
        if (span.StartsWith(Prefix))
        {
            span = span[Prefix.Length..];
        }

        return span.Trim().ToString();
    }
}
