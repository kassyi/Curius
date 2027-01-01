using System.Text.Json.Nodes;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Compares the kernels of a matrix in batches on the managed and native CPU paths.</summary>
/// <param name="repoRoot">The working tree whose compiler is tested.</param>
/// <param name="workDir">The directory of the batch project.</param>
internal sealed class MatrixRunner(string repoRoot, string workDir)
    : KernelBatchRunner<MatrixKernel, MatrixResult>(repoRoot, workDir, "[fuzz-matrix]")
{
    private readonly string _repoRoot = repoRoot;
    private readonly string _generatedDir = Path.Combine(workDir, "Generated");

    /// <inheritdoc/>
    protected override bool TryRefuse(MatrixKernel kernel, out MatrixResult result)
    {
        bool isRefused = MatrixCellEmitter.RenderTwin(kernel, out string? refusal) is null;
        result = new MatrixResult(kernel, MatrixOutcome.NotCompared, "no-oracle", refusal ?? string.Empty);
        return isRefused;
    }

    /// <inheritdoc/>
    protected override KernelBatchSources WriteBatch(IReadOnlyList<MatrixKernel> kernels)
    {
        var projects = FuzzBatchWorkspaceWriter.WriteBatch(
            MatrixCellEmitter.BuildBatch(kernels), _generatedDir, _repoRoot, writesGeneratedFiles: true);
        return new KernelBatchSources(projects.Cpu, Path.Combine(_generatedDir, "FuzzBatchKernels.cu.cs"));
    }

    /// <inheritdoc/>
    protected override MatrixResult BuildFailed(MatrixKernel kernel, KernelBuildError error)
    {
        // A diagnostic starts as an unexpected one; MatrixTally looks it up in matrix-expected.yml
        bool isDiagnostic = !error.IsNative && error.Code.StartsWith("CURI", StringComparison.Ordinal);
        if (error is { IsNative: false, IsGenerated: false } && !isDiagnostic)
        {
            throw new KernelBatchAbortException(
                $"{kernel.Name} is not valid C# ({error.Code}: {error.Message}); fix the axis tables. " +
                MatrixAxes.Describe(kernel.Values));
        }

        return new MatrixResult(
            kernel,
            isDiagnostic
                ? MatrixOutcome.UnexpectedDiagnostic
                : error.IsNative ? MatrixOutcome.NativeBuildFailure : MatrixOutcome.ManagedBuildFailure,
            error.Code,
            error.Message);
    }

    /// <inheritdoc/>
    protected override MatrixResult NotRun(MatrixKernel kernel, string code, string detail) =>
        new(kernel, MatrixOutcome.NotCompared, code, detail);

    /// <inheritdoc/>
    protected override MatrixResult ProcessFailed(MatrixKernel kernel, string code, string detail) =>
        new(kernel, MatrixOutcome.Mismatch, code, detail);

    /// <inheritdoc/>
    protected override MatrixResult ProcessFailedAfter(MatrixResult result, string code, string detail) =>
        new(
            result.Kernel,
            MatrixOutcome.Mismatch,
            code,
            $"{detail} (its result was {result.Outcome} {result.Code})",
            result.RanOnStack);

    /// <inheritdoc/>
    protected override MatrixResult ReadResult(MatrixKernel kernel, JsonObject line)
    {
        bool onStack = line["stack"]?.GetValue<bool>() ?? false;
        string actual = KernelBatchProcess.GetString(line, "actual") ?? string.Empty;
        switch (KernelBatchProcess.GetString(line, "status"))
        {
            // Both CPU paths must have run, or a match says nothing
            case "match" when line["compared"]?.GetValue<int>() == 2:
                return new MatrixResult(kernel, MatrixOutcome.Match, RanOnStack: onStack);
            case "mismatch":
                string code = KernelBatchProcess.GetString(line, "code") ?? string.Empty;
                string detail = $"{KernelBatchProcess.GetString(line, "column")}: " +
                    $"expected {KernelBatchProcess.GetString(line, "expected")}, got {actual}; " +
                    $"{line["differences"]} differences, digest {KernelBatchProcess.GetString(line, "digest")}";
                return new MatrixResult(kernel, MatrixOutcome.Mismatch, code, detail, onStack);
            default:
                return new MatrixResult(kernel, MatrixOutcome.NotCompared, "no-comparison", actual);
        }
    }
}
