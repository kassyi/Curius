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
    options.DeleteOldResults();
    var cases = options.Files.ConvertAll(ProbeCase.Read);
    options.CheckNames(cases);
    var clock = Stopwatch.StartNew();
    KernelBatchBuild.BuildPrerequisites(repoRoot);
    Log(string.Create(CultureInfo.InvariantCulture, $"compiler and runtime built in {clock.Elapsed.TotalSeconds:F1} s"));
    bool isIncomplete = false;
    foreach (var probeCase in cases)
    {
        var kernels = options.KernelsOf(probeCase);
        if (kernels.Count == 0)
        {
            Log($"{probeCase.Name}: skipped, --only names none of its kernels");
            continue;
        }

        clock.Restart();
        var oracle = ProbeOracle.Run(
            Path.Combine(options.OutDir, $"{probeCase.Name}.oracle"),
            new ProbeLog(repoRoot, options.OracleLogPath(probeCase.Name)),
            probeCase,
            kernels);
        Log(string.Create(
            CultureInfo.InvariantCulture,
            $"{probeCase.Name}: {oracle.Expected.Count} expected values from C# in {clock.Elapsed.TotalSeconds:F1} s"));

        foreach (string config in options.Configs)
        {
            isIncomplete |= RunCase(repoRoot, options, probeCase, oracle, config);
        }
    }

    return isIncomplete ? 1 : 0;
}
catch (KernelBatchAbortException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

bool RunCase(string repoRoot, ProbeOptions options, ProbeCase probeCase, ProbeOracle oracle, string config)
{
    var clock = Stopwatch.StartNew();
    var kernels = options.KernelsOf(probeCase);

    string workDir = Path.Combine(options.OutDir, $"{probeCase.Name}.{config}");
    var project = new ProbeProject(repoRoot, workDir, probeCase.Name, config);
    string resultPath = options.ResultPath(probeCase.Name, config);
    var log = new ProbeLog(repoRoot, resultPath + ProbeOptions.LogExtension);
    var diagnostics = options.HasDiagnostics
        ? Diagnose(repoRoot, log, project, probeCase, kernels)
        : new ProbeDiagnostics([], []);
    double diagSeconds = clock.Elapsed.TotalSeconds;
    Environment.SetEnvironmentVariable("CURIUS_PROBE_EXPECTED", oracle.ExpectedPath);
    var runner = new ProbeRunner(repoRoot, workDir, probeCase, project, diagnostics, oracle, log);
    var rows = new Dictionary<string, ProbeRow>(StringComparer.Ordinal);
    foreach (var row in runner.Run(kernels))
    {
        rows.Add(row.Kernel, row);
    }

    var ordered = kernels.ConvertAll(k => rows[k.Name] with
    {
        Oracle = rows[k.Name].Oracle ?? (oracle.TextOf(k.Name) is { } text ? k.WithoutId(text) : null),
    });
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

    // Without a native result of this run, a record can be of an earlier build
    string? compiler = ordered.Exists(static r => r.HasNativeRun) ? ProbeCompiler.Read(project.RunObjectDir) : null;
    string jsonPath = resultPath + ProbeOptions.JsonExtension;
    File.WriteAllText(jsonPath, JsonSerializer.Serialize(
        new { os = KernelBatchHostOs.Name, compiler, rows = ordered, shared = diagnostics.Shared }, json));
    int incomplete = ordered.FindAll(static r => !r.IsComplete).Count;
    Log(string.Create(
        CultureInfo.InvariantCulture,
        $"{probeCase.Name} {config}: {ordered.Count} kernels, {incomplete} without a result on both paths; diagnostics {diagSeconds:F1} s, " +
        $"build {runner.BuildTime.TotalSeconds:F1} s, run {runner.RunTime.TotalSeconds:F1} s, " +
        $"total {clock.Elapsed.TotalSeconds:F1} s; " +
        $"{KernelBatchHostOs.Name}{(compiler is null ? string.Empty : ", " + compiler)}; " +
        $"{KernelBatchWorkspace.PathIn(repoRoot, jsonPath)}"));
    return incomplete > 0;
}

static ProbeDiagnostics Diagnose(
    string repoRoot,
    ProbeLog log,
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
    string place = log.Add("build with analyzers", build.Stdout + build.Stderr);
    var diagnostics = ProbeDiagnostics.Read(errorLog, project.CasePath, probeCase, kernels);
    if (build.Status != 0 && diagnostics.Codes.Count == 0 && diagnostics.Shared.Count == 0)
    {
        throw new KernelBatchAbortException(
            $"The build failed without an error of the C# compiler; see {place}");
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
