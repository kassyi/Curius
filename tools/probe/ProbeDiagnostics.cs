using System.Text.Json;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>The errors that the C# compiler, the analyzers and the source generator report.</summary>
/// <param name="Codes">The codes of each kernel that has one, joined with <c>+</c>.</param>
/// <param name="Shared">The errors that belong to no kernel, one line each.</param>
internal sealed record ProbeDiagnostics(Dictionary<ProbeKernel, string> Codes, List<string> Shared)
{
    /// <summary>The property that makes the C# compiler write its diagnostics to <see cref="PrepareErrorLog"/>.</summary>
    public const string ErrorLogProperty = "<ErrorLog>$(MSBuildProjectName).sarif,version=2.1</ErrorLog>";

    /// <summary>
    /// Returns the path of the error log (SARIF) of <paramref name="project"/> and deletes the one of an earlier build,
    /// which a build that ends before the C# compiler would leave.
    /// </summary>
    public static string PrepareErrorLog(KernelBatchProject project)
    {
        string path = Path.ChangeExtension(project.ProjectPath, ".sarif");
        File.Delete(path);
        return path;
    }

    /// <summary>
    /// Reads the error log of the build of <paramref name="kernels"/>. An error in the case belongs to the kernel whose
    /// lines hold it, one in the generated C# to the kernel whose marker stands above and below it.
    /// </summary>
    /// <param name="errorLog">The path of the log; without the file, the compiler had nothing to do.</param>
    /// <param name="casePath">The path of the rendered case.</param>
    /// <param name="probeCase">The case.</param>
    /// <param name="kernels">The kernels that were built.</param>
    public static ProbeDiagnostics Read(
        string errorLog,
        string casePath,
        ProbeCase probeCase,
        IReadOnlyList<ProbeKernel> kernels)
    {
        var codes = new Dictionary<ProbeKernel, string>();
        var seen = new HashSet<(ProbeKernel? Kernel, string Text)>();
        var shared = new List<string>();
        foreach (var (file, line, code, message) in ReadErrors(errorLog))
        {
            var kernel = file.Equals(casePath, StringComparison.OrdinalIgnoreCase)
                ? probeCase.KernelAt(line)
                : file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) && File.Exists(file)
                    ? KernelBuildErrors.FindKernel(File.ReadAllLines(file), line, kernels)
                    : null;
            string text = $"{Path.GetFileName(file)}({line + 1}): {code}: {message}";
            if (!seen.Add((kernel, kernel is null ? text : code)))
            {
                continue;
            }

            if (kernel is null)
            {
                shared.Add(text);
            }
            else
            {
                codes[kernel] = codes.TryGetValue(kernel, out string? before) ? $"{before}+{code}" : code;
            }
        }

        return new ProbeDiagnostics(codes, shared);
    }

    // The lines count from 0; an error without a place has an empty file name
    private static List<(string File, int Line, string Code, string Message)> ReadErrors(string errorLog)
    {
        var errors = new List<(string, int, string, string)>();
        if (!File.Exists(errorLog))
        {
            return errors;
        }

        using var log = JsonDocument.Parse(File.ReadAllBytes(errorLog));
        foreach (var run in log.RootElement.GetProperty("runs").EnumerateArray())
        {
            foreach (var result in run.GetProperty("results").EnumerateArray())
            {
                if (result.GetProperty("level").GetString() != "error" || result.TryGetProperty("suppressions", out _))
                {
                    continue;
                }

                string file = string.Empty;
                int line = 0;
                if (result.TryGetProperty("locations", out var locations) && locations.GetArrayLength() > 0)
                {
                    var place = locations[0].GetProperty("physicalLocation");
                    file = PathOf(place.GetProperty("artifactLocation").GetProperty("uri").GetString());
                    line = place.GetProperty("region").GetProperty("startLine").GetInt32() - 1;
                }

                errors.Add((
                    file,
                    line,
                    result.GetProperty("ruleId").GetString() ?? "error",
                    result.GetProperty("message").GetProperty("text").GetString() ?? string.Empty));
            }
        }

        return errors;
    }

    private static string PathOf(string? uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var absolute) && absolute.IsFile
            ? Path.GetFullPath(absolute.LocalPath)
            : uri ?? string.Empty;
}
