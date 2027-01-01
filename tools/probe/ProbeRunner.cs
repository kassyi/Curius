using System.Globalization;
using System.Text.Json.Nodes;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>Builds and runs the kernels of a case that have no diagnostic.</summary>
/// <param name="repoRoot">The working tree whose compiler is probed.</param>
/// <param name="workDir">The directory of the projects.</param>
/// <param name="probeCase">The case.</param>
/// <param name="project">The projects of the configuration.</param>
/// <param name="diagnostics">The diagnostics of each kernel.</param>
/// <param name="oracle">The results of the kernels as plain C#.</param>
/// <param name="log">The log that takes the output of each build.</param>
internal class ProbeRunner(
    string repoRoot,
    string workDir,
    ProbeCase probeCase,
    ProbeProject project,
    ProbeDiagnostics diagnostics,
    ProbeOracle oracle,
    ProbeLog log)
    : KernelBatchRunner<ProbeKernel, ProbeRow>(repoRoot, workDir, "[probe]", buildPrerequisites: false)
{
    private const string ManagedMark = "@managed ";
    private const string NoExpected = "? ";

    /// <inheritdoc/>
    protected override void PrepareLogs()
    {
        // The log exists already, and the build with analyzers may have written to it
    }

    /// <inheritdoc/>
    protected override string WriteLog(int build, string text) =>
        log.Add(string.Create(CultureInfo.InvariantCulture, $"build {build}"), text);

    /// <inheritdoc/>
    protected override bool TryRefuse(ProbeKernel kernel, out ProbeRow result)
    {
        if (diagnostics.Codes.TryGetValue(kernel, out string? codes))
        {
            result = new ProbeRow(kernel.Name, codes, ProbeRow.None, ProbeRow.None, ProbeRow.None)
            {
                IsComplete = AreOfCurius(codes),
            };
            return true;
        }

        if (oracle.NotLaunched.Contains(kernel.Name))
        {
            result = NotRun(kernel, "no-launch", "its registration ends without a launch of the kernel");
            return true;
        }

        // An error outside every kernel breaks each build that holds the shared code
        result = NotRun(kernel, "shared-error", "an error outside every kernel");
        return diagnostics.Shared.Count > 0;
    }

    /// <inheritdoc/>
    protected override KernelBatchSources WriteBatch(IReadOnlyList<ProbeKernel> kernels) =>
        new(project.WriteRun(probeCase.Render(kernels)), project.CasePath);

    /// <inheritdoc/>
    protected override ProbeRow ReadResult(ProbeKernel kernel, JsonObject line)
    {
        if (KernelBatchProcess.GetString(line, "name") != kernel.Name)
        {
            throw new KernelBatchAbortException(
                $"The program reported {line["name"]} where {kernel.Name} runs; no result can be trusted.");
        }

        string managed = Result(kernel, line, "managed");
        string native = Result(kernel, line, "native");
        if (managed.StartsWith(NoExpected, StringComparison.Ordinal) && native != ProbeRow.NotRun &&
            !IsSame(managed, native))
        {
            native = "DIFFERS " + native;
        }

        return new ProbeRow(
            kernel.Name,
            ProbeRow.None,
            "ok",
            managed,
            native,
            Expected: KernelBatchProcess.GetString(line, "expected"),
            Oracle: KernelBatchProcess.GetString(line, "reason"))
        {
            IsComplete = managed != ProbeRow.NotRun && native != ProbeRow.NotRun,
        };
    }

    /// <inheritdoc/>
    protected override ProbeRow BuildFailed(ProbeKernel kernel, KernelBuildError error) =>
        new(kernel.Name, ProbeRow.None, error.Code, ProbeRow.None, ProbeRow.None, WithoutId(kernel, error.Message))
        {
            Managed = error.Code == KernelBuildError.Unlocated ? ProbeRow.NotRun : ProbeRow.None,
            Native = error.Code == KernelBuildError.Unlocated ? ProbeRow.NotRun : ProbeRow.None,
            IsComplete = AreOfCurius(error.Code),
        };

    /// <inheritdoc/>
    protected override ProbeRow NotRun(ProbeKernel kernel, string code, string detail) =>
        new(kernel.Name, ProbeRow.None, code, ProbeRow.NotRun, ProbeRow.NotRun, detail);

    /// <inheritdoc/>
    protected override ProbeRow ProcessFailed(ProbeKernel kernel, string code, string detail)
    {
        // The managed path ran when the program printed the result of this kernel, not of an earlier one, before the end
        string? managed = null;
        foreach (var range in detail.AsSpan().Split('\n'))
        {
            var line = detail.AsSpan(range);
            int mark = line.IndexOf(ManagedMark, StringComparison.Ordinal);
            if (mark >= 0)
            {
                managed = ManagedOf(kernel, line[(mark + ManagedMark.Length)..].ToString(), detail) ?? managed;
            }
        }

        return new ProbeRow(
            kernel.Name,
            ProbeRow.None,
            "ok",
            managed ?? code,
            managed is null ? ProbeRow.NotRun : code,
            detail);
    }

    /// <inheritdoc/>
    protected override ProbeRow ProcessFailedAfter(ProbeRow result, string code, string detail) =>
        result with
        {
            Native = $"{code} (its result was {result.Native})",
            Detail = detail,
            IsComplete = false,
        };

    private static string Result(ProbeKernel kernel, JsonObject line, string path) =>
        KernelBatchProcess.GetString(line, path) is { } text ? WithoutId(kernel, text) : ProbeRow.NotRun;

    // The marker is part of the method name in the build, not in the case
    private static string WithoutId(ProbeKernel kernel, string text) =>
        text.Replace(kernel.Id, string.Empty, StringComparison.Ordinal);

    // The message of an exception differs between the paths, its type must not
    private static bool IsSame(string managed, string native)
    {
        const string Throw = NoExpected + "THROW ";
        return managed == native ||
            (managed.StartsWith(Throw, StringComparison.Ordinal) &&
                native.StartsWith(managed[..(managed.IndexOf(':', StringComparison.Ordinal) + 1)], StringComparison.Ordinal));
    }

    private static string? ManagedOf(ProbeKernel kernel, string json, string detail)
    {
        if (KernelBatchProcess.ParseJsonLines(json) is not [var line])
        {
            throw new KernelBatchAbortException($"The program printed a line that is not JSON: {detail}");
        }

        return KernelBatchProcess.GetString(line, "name") == kernel.Name &&
            KernelBatchProcess.GetString(line, "managed") is { } managed
                ? WithoutId(kernel, managed)
                : null;
    }

    private static bool AreOfCurius(string codes)
    {
        foreach (var range in codes.AsSpan().Split('+'))
        {
            if (!codes.AsSpan(range).StartsWith("CURI", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
