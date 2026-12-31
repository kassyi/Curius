using System.Text.Json;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>
/// The results of the kernels of a case run as plain C#, without Curius: the threads of a block take turns and meet at the
/// barriers. A kernel that C# gives no result has a reason instead.
/// </summary>
/// <param name="Expected">The result of each kernel that has one, by its registered name.</param>
/// <param name="Reasons">Why the other kernels have none.</param>
/// <param name="ExpectedPath">
/// The JSON file with the result of each kernel that ran, <see langword="null"/> for one that C# gives none. A kernel that
/// is not in it did not compile without Curius, which says nothing about its result.
/// </param>
internal sealed record ProbeOracle(
    Dictionary<string, string> Expected,
    Dictionary<string, string> Reasons,
    string ExpectedPath)
{
    // A kernel that does not compile as plain C# is taken out; errors in what is left show in the next build
    private const int MaxBuilds = 3;

    /// <summary>Builds and runs the kernels as plain C#.</summary>
    public static ProbeOracle Run(string workDir, ProbeCase probeCase, List<ProbeKernel> kernels)
    {
        Directory.CreateDirectory(workDir);
        string casePath = Path.Combine(workDir, probeCase.Name + ".cs");
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        var results = new Dictionary<string, string?>(StringComparer.Ordinal);
        KernelBatchWorkspace.WriteIfChanged(
            Path.Combine(workDir, "Directory.Build.props"), KernelBatchWorkspace.BuildDirectoryBuildProps());
        foreach (string name in (string[])["Probe.cs", "OracleRun.cs", "OracleShim.cs"])
        {
            KernelBatchWorkspace.WriteIfChanged(Path.Combine(workDir, name), ProbeProject.ReadHarness(name));
        }

        KernelBatchWorkspace.WriteIfChanged(Path.Combine(workDir, "Oracle.csproj"), BuildXml(probeCase.Name));
        var project = KernelBatchProject.Create(workDir, "Oracle");
        if (Build(project, workDir, casePath, probeCase, kernels, reasons))
        {
            var run = KernelBatchProcess.Run(
                "dotnet", ["exec", project.OutputDll], workDir, KernelBatchBuild.RunTimeoutMs);
            var uncompiled = new HashSet<string>(reasons.Keys, StringComparer.Ordinal);
            foreach (var line in KernelBatchProcess.ParseJsonLines(run.Stdout))
            {
                if (KernelBatchProcess.GetString(line, "name") is not { } name)
                {
                    throw new KernelBatchAbortException("The C# run printed a result without a name.");
                }

                if (KernelBatchProcess.GetString(line, "expected") is { } text)
                {
                    expected.Add(name, WithoutIds(text, kernels));
                }
                else
                {
                    reasons[name] = KernelBatchProcess.GetString(line, "reason") ?? "no reason given";
                }
            }

            foreach (var kernel in kernels)
            {
                if (expected.TryGetValue(kernel.Name, out string? text))
                {
                    results.Add(kernel.Name, text);
                }
                else if (!uncompiled.Contains(kernel.Name))
                {
                    results.Add(kernel.Name, null);
                    reasons.TryAdd(kernel.Name, $"the C# run ended with {run.Status} before its result");
                }
            }
        }

        string path = Path.Combine(workDir, "expected.json");
        File.WriteAllText(path, JsonSerializer.Serialize(results));
        return new ProbeOracle(expected, reasons, path);
    }

    /// <summary>Returns the result of the kernel, or the reason why it has none in parentheses.</summary>
    public string? TextOf(string kernel) =>
        Expected.TryGetValue(kernel, out string? text) ? text
        : Reasons.TryGetValue(kernel, out string? reason) ? $"({reason})"
        : null;

    private static bool Build(
        KernelBatchProject project,
        string workDir,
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
            File.WriteAllText(Path.Combine(workDir, "build.log"), build.Stdout + build.Stderr);
            if (build.Status == 0)
            {
                return true;
            }

            var errors = ProbeDiagnostics.Read(errorLog, casePath, probeCase, left);
            if (errors.Shared.Count > 0 || errors.Codes.Count == 0)
            {
                failure = errors.Shared.Count > 0 ? $"shared code: {errors.Shared[0]}" : failure;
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

        return false;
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
