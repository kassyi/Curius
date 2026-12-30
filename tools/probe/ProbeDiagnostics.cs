using System.Globalization;
using System.Text.RegularExpressions;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>The errors of the build with analyzers.</summary>
/// <param name="Codes">The codes of each kernel that has one, joined with <c>+</c>.</param>
/// <param name="Shared">The errors that belong to no kernel, one line each.</param>
internal sealed partial record ProbeDiagnostics(Dictionary<ProbeKernel, string> Codes, List<string> Shared)
{
    /// <summary>
    /// Reads the output of the build of <paramref name="kernels"/>. An error in the case belongs to the kernel whose
    /// lines hold it, one in the generated C# to the kernel whose marker stands above and below it.
    /// </summary>
    public static ProbeDiagnostics Read(
        string output,
        string casePath,
        ProbeCase probeCase,
        IReadOnlyList<ProbeKernel> kernels)
    {
        var codes = new Dictionary<ProbeKernel, string>();
        var seen = new HashSet<(ProbeKernel? Kernel, string Text)>();
        var shared = new List<string>();
        foreach (Match match in ErrorLine().Matches(output))
        {
            string code = match.Groups["code"].Value;
            string file = Path.GetFullPath(match.Groups["file"].Value.Trim());
            int line = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture) - 1;
            var kernel = file.Equals(casePath, StringComparison.OrdinalIgnoreCase)
                ? probeCase.KernelAt(line)
                : file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) && File.Exists(file)
                    ? KernelBuildErrors.FindKernel(File.ReadAllLines(file), line, kernels)
                    : null;
            if (!seen.Add((kernel, kernel is null ? match.Value.Trim() : code)))
            {
                continue;
            }

            if (kernel is null)
            {
                shared.Add(match.Value.Trim());
            }
            else
            {
                codes[kernel] = codes.TryGetValue(kernel, out string? before) ? $"{before}+{code}" : code;
            }
        }

        return new ProbeDiagnostics(codes, shared);
    }

    [GeneratedRegex(@"^(?<file>[^\r\n]*?)\((?<line>\d+)(,\d+)*\): error (?<code>\w+): [^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex ErrorLine();
}
