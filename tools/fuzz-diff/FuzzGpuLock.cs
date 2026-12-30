using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Finds the GPU architecture and the GPU lock for the CUDA runs of <c>fuzz-diff</c>.</summary>
internal static class FuzzGpuLock
{
    /// <summary>
    /// The environment variable in which a launching script lists its own process ids, so that a run it started under
    /// the GPU lock recognizes the lock as its own.
    /// </summary>
    internal const string LauncherPidsVariable = "FUZZ_DIFF_LAUNCHER_PIDS";

    /// <summary>The exit code of <c>scripts/human/gpu-lock.js</c> when it gave up waiting for the lock.</summary>
    internal const int GpuLockWaitTimeoutStatus = 3;

    /// <summary>
    /// Whether a run through <c>scripts/human/gpu-lock.js</c> ended because the lock wait timed out: the script exits
    /// with <see cref="GpuLockWaitTimeoutStatus"/> and says it gave up, so a command that exits with the same code is
    /// not mistaken for it.
    /// </summary>
    internal static bool IsGpuLockWaitTimeout(KernelProcessResult result) =>
        !result.TimedOut &&
        result.Status == GpuLockWaitTimeoutStatus &&
        result.Stderr.Contains("[gpu-lock] gave up", StringComparison.Ordinal);

    /// <summary>
    /// Detects the compute capability of the first GPU as a <c>CuriusTargetArchitectures</c> value, or
    /// <see langword="null"/>.
    /// </summary>
    internal static string? DetectHostCudaArch(string repoRoot)
    {
        try
        {
            var result = KernelBatchProcess.Run("nvidia-smi", ["--query-gpu=compute_cap", "--format=csv,noheader"], repoRoot, 15_000);
            if (result.Status != 0)
            {
                return null;
            }

            foreach (Range range in result.Stdout.AsSpan().Split('\n'))
            {
                ReadOnlySpan<char> line = result.Stdout.AsSpan(range).Trim();
                int dot = line.IndexOf('.');
                if (dot > 0 &&
                    dot == line.LastIndexOf('.') &&
                    IsDigits(line[..dot]) &&
                    IsDigits(line[(dot + 1)..]))
                {
                    string digits = string.Concat(line[..dot], line[(dot + 1)..]);
                    return $"compute_{digits},sm_{digits}";
                }
            }

            return null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether this process runs under <c>scripts/human/gpu-lock.js</c>: the owner of the shared lock of the main
    /// checkout of <paramref name="repoRoot"/> is this process or a launcher listed in
    /// <see cref="LauncherPidsVariable"/>.
    /// </summary>
    internal static bool IsAlreadyInsideGpuLock(string repoRoot)
    {
        try
        {
            var git = KernelBatchProcess.Run("git", ["rev-parse", "--git-common-dir"], repoRoot, 15_000);
            string commonDir = git.Stdout.AsSpan().Trim().ToString();
            string mainRoot = git.Status == 0 && commonDir.Length > 0
                ? Path.GetFullPath(Path.Combine(Path.GetFullPath(commonDir, repoRoot), ".."))
                : repoRoot;
            string ownerPath = Path.Combine(mainRoot, "tmp", "gpu-test-lock", "owner.json");
            return IsAlreadyInsideGpuLock(
                ownerPath,
                Environment.ProcessId,
                Environment.GetEnvironmentVariable(LauncherPidsVariable));
        }
        catch (Win32Exception ex)
        {
            Trace.WriteLine($"Could not find the GPU lock: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Whether the lock owner recorded in <paramref name="ownerPath"/> is <paramref name="processId"/> or one of the
    /// comma-separated <paramref name="launcherPids"/>. A missing or unreadable owner file is no lock of ours.
    /// </summary>
    internal static bool IsAlreadyInsideGpuLock(string ownerPath, int processId, string? launcherPids)
    {
        try
        {
            if (!File.Exists(ownerPath))
            {
                return false;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(ownerPath));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("pid", out var pidProperty) ||
                !pidProperty.TryGetInt32(out int ownerPid))
            {
                return false;
            }

            return ownerPid == processId || IsListed(ownerPid, launcherPids);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Could not read the GPU lock owner: {ex.Message}");
            return false;
        }
    }

    private static bool IsListed(int pid, string? pids)
    {
        if (string.IsNullOrEmpty(pids))
        {
            return false;
        }

        foreach (Range range in pids.AsSpan().Split(','))
        {
            if (int.TryParse(pids.AsSpan(range), out int listed) && listed == pid)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDigits(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return false;
        }

        foreach (char c in text)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
