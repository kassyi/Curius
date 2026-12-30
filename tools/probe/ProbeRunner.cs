using System.Text.Json.Nodes;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>Builds and runs the kernels of a case that have no diagnostic.</summary>
/// <param name="repoRoot">The working tree whose compiler is probed.</param>
/// <param name="workDir">The directory of the projects.</param>
/// <param name="probeCase">The case.</param>
/// <param name="project">The projects of the configuration.</param>
/// <param name="diagnostics">The diagnostics of each kernel.</param>
internal sealed class ProbeRunner(
    string repoRoot,
    string workDir,
    ProbeCase probeCase,
    ProbeProject project,
    ProbeDiagnostics diagnostics)
    : KernelBatchRunner<ProbeKernel, ProbeRow>(repoRoot, workDir, "[probe]", buildPrerequisites: false)
{
    private const string ManagedMark = "@managed ";
    private const string NoExpected = "? ";

    /// <inheritdoc/>
    protected override bool TryRefuse(ProbeKernel kernel, out ProbeRow result)
    {
        if (diagnostics.Codes.TryGetValue(kernel, out string? codes))
        {
            result = new ProbeRow(kernel.Name, codes, ProbeRow.None, ProbeRow.None, ProbeRow.None);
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
            Expected: KernelBatchProcess.GetString(line, "expected"));
    }

    /// <inheritdoc/>
    protected override ProbeRow BuildFailed(ProbeKernel kernel, KernelBuildError error) =>
        new(kernel.Name, ProbeRow.None, error.Code, ProbeRow.None, ProbeRow.None, WithoutId(kernel, error.Message))
        {
            Managed = error.Code == "unlocated" ? ProbeRow.NotRun : ProbeRow.None,
            Native = error.Code == "unlocated" ? ProbeRow.NotRun : ProbeRow.None,
        };

    /// <inheritdoc/>
    protected override ProbeRow NotRun(ProbeKernel kernel, string code, string detail) =>
        new(kernel.Name, ProbeRow.None, code, ProbeRow.NotRun, ProbeRow.NotRun, detail);

    /// <inheritdoc/>
    protected override ProbeRow ProcessFailed(ProbeKernel kernel, string code, string detail)
    {
        // The managed path ran when the program printed its result before the end
        string? managed = null;
        foreach (var range in detail.AsSpan().Split('\n'))
        {
            var line = detail.AsSpan(range);
            int mark = line.IndexOf(ManagedMark, StringComparison.Ordinal);
            if (mark >= 0)
            {
                managed = Last(line[(mark + ManagedMark.Length)..].ToString(), detail);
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
        result with { Native = $"{code} (its result was {result.Native})", Detail = detail };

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

    private static string? Last(string json, string detail) =>
        KernelBatchProcess.ParseJsonLines(json) is [var line]
            ? KernelBatchProcess.GetString(line, "managed")
            : throw new KernelBatchAbortException($"The program printed a line that is not JSON: {detail}");
}
