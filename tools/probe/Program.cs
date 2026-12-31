using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Kassyi.Curius.Tools.Probe;

const int ColumnWidth = 60;
var json = new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};
if (Array.IndexOf(args, "--help") >= 0)
{
    Console.Out.WriteLine(ProbeOptions.Help);
    return 0;
}

try
{
    string repoRoot = FindRepoRoot();
    var options = ProbeOptions.Parse(args, repoRoot);
    var cases = options.Files.ConvertAll(ProbeCase.Read);
    var clock = Stopwatch.StartNew();
    KernelBatchBuild.BuildPrerequisites(repoRoot);
    Log(string.Create(CultureInfo.InvariantCulture, $"compiler and runtime built in {clock.Elapsed.TotalSeconds:F1} s"));
    bool isMissing = false;
    foreach (var probeCase in cases)
    {
        clock.Restart();
        var oracle = ProbeOracle.Run(
            Path.Combine(options.OutDir, $"{probeCase.Name}.oracle"), probeCase, KernelsOf(options, probeCase));
        Log(string.Create(
            CultureInfo.InvariantCulture,
            $"{probeCase.Name}: {oracle.Expected.Count} expected values from C# in {clock.Elapsed.TotalSeconds:F1} s"));

        foreach (string config in options.Configs)
        {
            isMissing |= RunCase(repoRoot, options, probeCase, oracle, config);
        }
    }

    return isMissing ? 1 : 0;
}
catch (KernelBatchAbortException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

bool RunCase(string repoRoot, ProbeOptions options, ProbeCase probeCase, ProbeOracle oracle, string config)
{
    var clock = Stopwatch.StartNew();
    var kernels = KernelsOf(options, probeCase);

    string workDir = Path.Combine(options.OutDir, $"{probeCase.Name}.{config}");
    var project = new ProbeProject(repoRoot, workDir, probeCase.Name, config);
    var diagnostics = options.HasDiagnostics
        ? Diagnose(repoRoot, workDir, project, probeCase, kernels)
        : new ProbeDiagnostics([], []);
    double diagSeconds = clock.Elapsed.TotalSeconds;
    Environment.SetEnvironmentVariable("CURIUS_PROBE_EXPECTED", oracle.ExpectedPath);
    var runner = new ProbeRunner(repoRoot, workDir, probeCase, project, diagnostics);
    var rows = new Dictionary<string, ProbeRow>(StringComparer.Ordinal);
    foreach (var row in runner.Run(kernels))
    {
        rows.Add(row.Kernel, row with { Oracle = oracle.TextOf(row.Kernel) });
    }

    var ordered = kernels.ConvertAll(k => rows[k.Name]);
    Console.Out.WriteLine($"{"kernel",-16} {"config",-6} {"diag",-10} {"build",-12} {"managed",-ColumnWidth} native");
    foreach (var row in ordered)
    {
        Console.Out.WriteLine(
            $"{row.Kernel,-16} {config,-6} {row.Diag,-10} {row.Build,-12} {Cut(row.Managed),-ColumnWidth} {Cut(row.Native)}");
    }

    if (!options.HasDiagnostics)
    {
        Console.Out.WriteLine("The diagnostics were not read; --diag reads them.");
    }

    foreach (string error in diagnostics.Shared)
    {
        Console.Out.WriteLine($"outside every kernel: {error}");
    }

    string jsonPath = Path.Combine(options.OutDir, $"{probeCase.Name}.{config}.json");
    File.WriteAllText(jsonPath, JsonSerializer.Serialize(new { rows = ordered, shared = diagnostics.Shared }, json));
    int missing = ordered.FindAll(static r => r.IsMissing).Count;
    Log(string.Create(
        CultureInfo.InvariantCulture,
        $"{probeCase.Name} {config}: {ordered.Count} kernels, {missing} not run; diagnostics {diagSeconds:F1} s, " +
        $"build {runner.BuildTime.TotalSeconds:F1} s, run {runner.RunTime.TotalSeconds:F1} s, " +
        $"total {clock.Elapsed.TotalSeconds:F1} s; {jsonPath}"));
    return missing > 0;
}

static List<ProbeKernel> KernelsOf(ProbeOptions options, ProbeCase probeCase)
{
    var kernels = options.Only.Count == 0
        ? probeCase.Kernels
        : probeCase.Kernels.FindAll(k => options.Only.Contains(k.Name));
    return kernels.Count > 0
        ? kernels
        : throw new KernelBatchAbortException($"{probeCase.Name}: no kernel to run.");
}

static ProbeDiagnostics Diagnose(
    string repoRoot,
    string workDir,
    ProbeProject project,
    ProbeCase probeCase,
    List<ProbeKernel> kernels)
{
    var diagProject = project.WriteDiagnostics(probeCase.Render(kernels));
    string errorLog = ProbeDiagnostics.PrepareErrorLog(diagProject);
    var build = KernelBatchProcess.Run(
        "dotnet",
        KernelBatchBuild.BuildArguments(
            diagProject.ProjectPath, File.Exists(diagProject.AssetsFile), "--no-dependencies"),
        repoRoot,
        KernelBatchBuild.BuildTimeoutMs);
    string log = Path.Combine(workDir, "diag-build.log");
    File.WriteAllText(log, build.Stdout + build.Stderr);
    var diagnostics = ProbeDiagnostics.Read(errorLog, project.CasePath, probeCase, kernels);
    if (build.Status != 0 && diagnostics.Codes.Count == 0 && diagnostics.Shared.Count == 0)
    {
        throw new KernelBatchAbortException($"The build failed without an error of the C# compiler; see {log}.");
    }

    return diagnostics;
}

static void Log(string text) => Console.Out.WriteLine("[probe] " + text);

static string Cut(string text) => text.Length <= ColumnWidth ? text : text[..(ColumnWidth - 3)] + "...";

static string FindRepoRoot()
{
    for (string? at = Environment.CurrentDirectory; at is not null; at = Path.GetDirectoryName(at))
    {
        if (File.Exists(Path.Combine(at, "tools", "probe", "Kassyi.Curius.Tools.Probe.csproj")))
        {
            return at;
        }
    }

    throw new KernelBatchAbortException("Run the tool inside the repository.");
}
