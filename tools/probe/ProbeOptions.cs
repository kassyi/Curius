namespace Kassyi.Curius.Tools.Probe;

/// <summary>The command line.</summary>
/// <param name="Files">The case files.</param>
/// <param name="Configs">The configurations to run.</param>
/// <param name="Only">The names of the kernels to run; empty for all.</param>
/// <param name="HasDiagnostics">Whether a build with analyzers reports the diagnostics first.</param>
/// <param name="OutDir">Where the projects go.</param>
/// <param name="ResultsDir">Where the JSON results and the logs go.</param>
internal sealed record ProbeOptions(
    List<string> Files,
    List<string> Configs,
    List<string> Only,
    bool HasDiagnostics,
    string OutDir,
    string ResultsDir)
{
    /// <summary>The help text.</summary>
    public const string Help =
        """
        Usage: just probe <case.cs>... [--config auto,sm,stack] [--only <name>,...] [--diag] [--out <folder>]

        --only skips a file that has none of the named kernels.

        The results go to TestResults/probe. --out puts them and the projects into a folder below tmp/ or outside the
        worktree. Each JSON file and each summary line name the system and, when the kernels ran on the native path, the
        C++ compiler that built them; run.json holds the arguments and the exit code. A free remote worker may take the
        run: set the environment variable CURIUS_JOB_QUEUE_OFFLOAD=0 to run it here.

        A case file registers kernels as top-level statements and then declares them:

          using static K;
          Probe.Add("Swap", () => { var r = new int[32]; LaunchSwap(r, gridDimX: 1, blockDimX: 32); return Probe.Text(r); });
          static partial class K { [GpuKernel] public static void Swap(int[] r) { ... } }

        Besides the registrations, the top-level statements may only be functions and constants: a variable would carry the
        result of one run into the next. A static field of a type does the same and is not refused, so do not write to one.
        Probe.Add compares each path with the kernel run as C#. A kernel that C# gives no result, such as one that calls
        Warp.ActiveMask, shows "? <value>", and "DIFFERS" when the paths do not agree. The JSON file says why.
        The expected value is the one .NET gives. In the few forms where .NET differs from the C# standard, a correct path is
        "WRONG" and a path that follows .NET is "ok": see section 6.2 of docs/spec/en/01_language/06_semantics.md.
        A kernel with a data race has no expected value when its result depends on the order of the threads, or when the
        managed path reports the race. Other races are not found, such as r[0]++ in every block: there, neither "ok" nor
        "WRONG" means anything.
        A registration that ends without a launch is found only for a kernel that compiles as plain C#.
        Probe.Check takes a verdict written by hand (Probe.Compare).
        --diag also builds each configuration with the analyzers, fills the diag column and does not run a kernel with an
        error; without it, the column stays "-".
        Exit code: 0 when every kernel has a result on both paths or a diagnostic of Curius, also when a result is WRONG;
        1 when a kernel has none (a crash, a hang, no launch, a build error); 2 for a wrong command line or case,
        or when the tool cannot be built or stops early: results in the folder can then be of an earlier run.
        """;

    /// <summary>The extension of the rows of a case.</summary>
    public const string JsonExtension = ".json";

    /// <summary>The extension of the output of the builds.</summary>
    public const string LogExtension = ".log";

    // Stands where the configuration does in the name of a file
    private const string OracleName = "oracle";

    /// <summary>Reads the arguments.</summary>
    /// <exception cref="KernelBatchAbortException">An argument is wrong.</exception>
    public static ProbeOptions Parse(string[] args, string repoRoot)
    {
        var files = new List<string>();
        List<string> configs = ["auto"];
        List<string> only = [];
        bool hasDiagnostics = false;
        string outDir = Path.Combine(repoRoot, "tmp", "tool-owned", "probe");
        string? resultsDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--config":
                    configs = Names(Value(ref i));
                    break;
                case "--only":
                    only = Names(Value(ref i));
                    break;
                case "--diag":
                    hasDiagnostics = true;
                    break;
                case "--out":
                    outDir = Path.GetFullPath(Value(ref i));
                    break;
                case "--results": // set by scripts/human/probe.js
                    resultsDir = Path.GetFullPath(Value(ref i));
                    break;
                case ['-', ..] unknown:
                    throw new KernelBatchAbortException($"Unknown option '{unknown}'.\n\n{Help}");
                case var file:
                    files.Add(Path.GetFullPath(file));
                    break;
            }
        }

        foreach (string config in configs)
        {
            if (Array.IndexOf(ProbeProject.Configurations, config) < 0)
            {
                throw new KernelBatchAbortException($"Unknown configuration '{config}'.\n\n{Help}");
            }
        }

        var caseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            // The folders and the JSON files are named after the case
            if (!caseNames.Add(Path.GetFileNameWithoutExtension(file)))
            {
                throw new KernelBatchAbortException($"Two case files are named {Path.GetFileName(file)}; rename one.");
            }
        }

        return files.Count > 0
            ? new ProbeOptions(files, configs, only, hasDiagnostics, outDir, resultsDir ?? outDir)
            : throw new KernelBatchAbortException(Help);

        string Value(ref int i) =>
            ++i < args.Length ? args[i] : throw new KernelBatchAbortException($"{args[i - 1]} needs a value.\n\n{Help}");
    }

    /// <summary>Returns the path of the results of a case and a configuration, without an extension.</summary>
    public string ResultPath(string caseName, string config) => Path.Combine(ResultsDir, $"{caseName}.{config}");

    /// <summary>Returns the path of the output of the builds of a case as plain C#.</summary>
    public string OracleLogPath(string caseName) => ResultPath(caseName, OracleName) + LogExtension;

    /// <summary>
    /// Deletes the results that an earlier run left for the cases and configurations of this one, so that a run that
    /// ends early leaves none that look like its own.
    /// </summary>
    /// <exception cref="KernelBatchAbortException">A file cannot be deleted.</exception>
    public void DeleteOldResults()
    {
        Directory.CreateDirectory(ResultsDir);
        foreach (string file in Files)
        {
            string caseName = Path.GetFileNameWithoutExtension(file);
            DeleteOldResult(OracleLogPath(caseName));
            foreach (string config in Configs)
            {
                string path = ResultPath(caseName, config);
                DeleteOldResult(path + JsonExtension);
                DeleteOldResult(path + LogExtension);
            }
        }
    }

    /// <summary>Checks that each name of <see cref="Only"/> is a kernel of a case.</summary>
    /// <exception cref="KernelBatchAbortException">A name is not registered.</exception>
    public void CheckNames(List<ProbeCase> cases)
    {
        foreach (string name in Only)
        {
            if (!cases.Exists(c => c.Kernels.Exists(k => k.Name == name)))
            {
                throw new KernelBatchAbortException($"--only: no case registers a kernel named '{name}'.");
            }
        }
    }

    /// <summary>Returns the kernels of the case to run; none when <see cref="Only"/> names kernels of other cases.</summary>
    /// <exception cref="KernelBatchAbortException">The case registers no kernel.</exception>
    public List<ProbeKernel> KernelsOf(ProbeCase probeCase)
    {
        var kernels = Only.Count == 0 ? probeCase.Kernels : probeCase.Kernels.FindAll(k => Only.Contains(k.Name));
        return kernels.Count > 0 || Only.Count > 0
            ? kernels
            : throw new KernelBatchAbortException($"{probeCase.Name}: no kernel to run.");
    }

    private static void DeleteOldResult(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new KernelBatchAbortException($"Cannot delete the result of an earlier run: {ex.Message}");
        }
    }

    private static List<string> Names(string list)
    {
        var names = new List<string>();
        foreach (var range in list.AsSpan().Split(','))
        {
            names.Add(list[range]);
        }

        return names;
    }
}
