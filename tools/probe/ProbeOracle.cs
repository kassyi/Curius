using System.Globalization;
using System.Text.Json;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>
/// The results of the kernels of a case run as plain C#, without Curius: the threads of a block take turns and meet at the
/// barriers. A kernel that C# gives no result has a reason instead.
/// </summary>
/// <param name="Expected">The result of each kernel that has one, by its registered name.</param>
/// <param name="Reasons">Why the other kernels have none.</param>
/// <param name="NotLaunched">The kernels whose registration ends without a launch.</param>
/// <param name="ExpectedPath">The JSON file of <paramref name="Expected"/>.</param>
internal sealed record ProbeOracle(
    Dictionary<string, string> Expected,
    Dictionary<string, string> Reasons,
    HashSet<string> NotLaunched,
    string ExpectedPath)
{
    // A kernel that does not compile as plain C# is taken out; errors in what is left show in the next build
    private const int MaxBuilds = 3;

    /// <summary>Builds and runs the kernels as plain C#.</summary>
    /// <param name="workDir">The directory of the project.</param>
    /// <param name="log">The log that takes the output of each build.</param>
    /// <param name="probeCase">The case.</param>
    /// <param name="kernels">The kernels to run.</param>
    public static ProbeOracle Run(
        string workDir,
        ProbeLog log,
        ProbeCase probeCase,
        List<ProbeKernel> kernels)
    {
        Directory.CreateDirectory(workDir);
        string casePath = Path.Combine(workDir, probeCase.Name + ".cs");
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        var notLaunched = new HashSet<string>(StringComparer.Ordinal);
        KernelBatchWorkspace.WriteIfChanged(
            Path.Combine(workDir, "Directory.Build.props"), KernelBatchWorkspace.BuildDirectoryBuildProps());
        foreach (string name in (string[])["Probe.cs", "OracleRun.cs", "OracleShim.cs"])
        {
            KernelBatchWorkspace.WriteIfChanged(Path.Combine(workDir, name), ProbeProject.ReadHarness(name));
        }

        KernelBatchWorkspace.WriteIfChanged(Path.Combine(workDir, "Oracle.csproj"), BuildXml(probeCase.Name));
        var project = KernelBatchProject.Create(workDir, "Oracle");
        var built = Build(project, workDir, log, casePath, probeCase, kernels, reasons);
        int next = 0;
        while (next < built.Count)
        {
            var run = KernelBatchProcess.Run(
                "dotnet",
                ["exec", project.OutputDll, next.ToString(CultureInfo.InvariantCulture)],
                workDir,
                KernelBatchBuild.RunTimeoutMs);
            foreach (var line in KernelBatchProcess.ParseJsonLines(run.Stdout))
            {
                if (next >= built.Count || KernelBatchProcess.GetString(line, "name") != built[next].Name)
                {
                    throw new KernelBatchAbortException(
                        $"The C# run printed {line.ToJsonString()} out of order; no result can be trusted.");
                }

                string name = built[next++].Name;
                if (KernelBatchProcess.GetString(line, "expected") is { } text)
                {
                    expected.Add(name, WithoutIds(text, kernels));
                }
                else
                {
                    reasons[name] = KernelBatchProcess.GetString(line, "reason") ?? "no reason given";
                }

                if (line["launched"]?.GetValue<bool>() != true)
                {
                    notLaunched.Add(name);
                }
            }

            if (next < built.Count)
            {
                // The process ended inside this kernel; the next process goes on with the one after it
                reasons[built[next++].Name] = run.TimedOut
                    ? "the C# run did not end in time"
                    : $"the C# run ended with {run.Status} before its result";
            }
        }

        string path = Path.Combine(workDir, "expected.json");
        File.WriteAllText(path, JsonSerializer.Serialize(expected));
        return new ProbeOracle(expected, reasons, notLaunched, path);
    }

    /// <summary>Returns the result of the kernel, or the reason why it has none in parentheses.</summary>
    public string? TextOf(string kernel) =>
        Expected.TryGetValue(kernel, out string? text) ? text
        : Reasons.TryGetValue(kernel, out string? reason) ? $"({reason})"
        : null;

    // Returns the kernels of the program in the order it runs them, or none when there is no program
    private static List<ProbeKernel> Build(
        KernelBatchProject project,
        string workDir,
        ProbeLog log,
        string casePath,
        ProbeCase probeCase,
        List<ProbeKernel> kernels,
        Dictionary<string, string> reasons)
    {
        var left = new List<ProbeKernel>(kernels);
        string failure = "its C# build failed";
        for (int i = 0; i < MaxBuilds && left.Count > 0; i++)
        {
            KernelBatchWorkspace.WriteIfChanged(casePath, probeCase.Render(left, withLaunchers: true));
            string errorLog = ProbeDiagnostics.PrepareErrorLog(project);
            var build = KernelBatchProcess.Run(
                "dotnet",
                KernelBatchBuild.BuildArguments(project.ProjectPath, File.Exists(project.AssetsFile)),
                workDir,
                KernelBatchBuild.BuildTimeoutMs);
            string place = log.Add(
                string.Create(CultureInfo.InvariantCulture, $"build {i + 1}"), build.Stdout + build.Stderr);
            if (build.Status == 0)
            {
                return left;
            }

            var errors = ProbeDiagnostics.Read(errorLog, casePath, probeCase, left);
            if (errors.Shared.Count > 0 || errors.Codes.Count == 0)
            {
                failure = errors.Shared.Count > 0 ? $"shared code: {errors.Shared[0]}" : $"{failure}; see {place}";
                break;
            }

            foreach (var (kernel, codes) in errors.Codes)
            {
                reasons[kernel.Name] = $"does not compile as plain C#: {codes}";
                left.Remove(kernel);
            }
        }

        foreach (var kernel in left)
        {
            reasons[kernel.Name] = failure;
        }

        return [];
    }

    private static string WithoutIds(string text, List<ProbeKernel> kernels)
    {
        foreach (var kernel in kernels)
        {
            text = text.Replace(kernel.Id, string.Empty, StringComparison.Ordinal);
        }

        return text;
    }

    private static string BuildXml(string caseName) =>
        $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <LangVersion>preview</LangVersion>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <RunAnalyzers>false</RunAnalyzers>
            {ProbeDiagnostics.ErrorLogProperty}
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
          </PropertyGroup>

          <ItemGroup>
            <Compile Include="{caseName}.cs" />
            <Compile Include="Probe.cs" />
            <Compile Include="OracleRun.cs" />
            <Compile Include="OracleShim.cs" />
          </ItemGroup>
        </Project>
        """;
}
