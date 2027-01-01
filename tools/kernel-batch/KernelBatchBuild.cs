namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>Builds the batch projects and the projects they reference.</summary>
public static class KernelBatchBuild
{
    /// <summary>The configuration the batch projects are built in.</summary>
    public const string Configuration = "Debug";

    /// <summary>The time limit of one build.</summary>
    public const int BuildTimeoutMs = 240_000;

    /// <summary>The time limit of one run of a batch.</summary>
    public const int RunTimeoutMs = 120_000;

    // The projects the batch projects reference with --no-dependencies, so they are built first.
    private static readonly string[] s_prerequisiteProjects =
    [
        "src/Core/Kassyi.Curius.Core/Kassyi.Curius.Core.csproj",
        "src/Runtime/Kassyi.Curius.Runtime/Kassyi.Curius.Runtime.csproj",
        "src/Compiler/Kassyi.Curius.Compiler/Kassyi.Curius.Compiler.csproj",
        "src/Compiler/Kassyi.Curius.Compiler.Tasks/Kassyi.Curius.Compiler.Tasks.csproj",
    ];

    /// <summary>
    /// Gets the arguments of a Debug <c>dotnet build</c>; <c>--no-restore</c> when <paramref name="restoredAssets"/>.
    /// </summary>
    public static List<string> BuildArguments(string project, bool restoredAssets, params string[] extra)
    {
        var args = new List<string>
        {
            "build", project, "-c", Configuration, "-m:1", "-nodeReuse:false",
        };
        args.AddRange(extra);
        if (restoredAssets)
        {
            args.Add("--no-restore");
        }

        return args;
    }

    /// <summary>
    /// Builds Core, Runtime, the compiler and its MSBuild tasks. Call it on every run, so that the batches never test a
    /// stale compiler; an up-to-date build takes a few seconds. The batch projects reference the built DLLs with
    /// <c>--no-dependencies</c>.
    /// </summary>
    /// <param name="repoRoot">The working tree.</param>
    /// <param name="logDirectory">An existing directory that gets the output of each build, or <see langword="null"/>.
    /// </param>
    public static void BuildPrerequisites(string repoRoot, string? logDirectory = null)
    {
        foreach (string relativePath in s_prerequisiteProjects)
        {
            string project = Path.Combine(repoRoot, relativePath);
            var arguments = BuildArguments(project, restoredAssets: false);
            int timeoutMs = BuildTimeoutMs;
            var result = KernelBatchProcess.Run("dotnet", arguments, repoRoot, timeoutMs);
            string place = string.Empty;
            if (logDirectory is not null)
            {
                string log = Path.Combine(
                    logDirectory, $"build-prerequisite-{Path.GetFileNameWithoutExtension(relativePath)}.log");
                File.WriteAllText(log, result.Stdout + result.Stderr);
                place = $"; see {KernelBatchWorkspace.PathIn(repoRoot, log)}";
            }

            if (result.Status != 0)
            {
                Console.Error.WriteLine(result.Stdout);
                Console.Error.WriteLine(result.Stderr);
                throw new KernelBatchAbortException($"Failed to build prerequisite project: {project}{place}");
            }
        }
    }
}
