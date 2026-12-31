using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>The outcome of one child process.</summary>
/// <param name="Status">The exit code; <c>124</c> when the process timed out.</param>
/// <param name="TimedOut">Whether the process was stopped at its time limit.</param>
/// <param name="Stdout">The standard output.</param>
/// <param name="Stderr">The standard error.</param>
public readonly record struct KernelProcessResult(int Status, bool TimedOut, string Stdout, string Stderr);

/// <summary>Raised when a batch cannot be built or run and the tool cannot go on.</summary>
public sealed class KernelBatchAbortException(string message) : Exception(message);

/// <summary>Starts the child processes of a tool and reads what they print.</summary>
public static class KernelBatchProcess
{
    /// <summary>Runs <paramref name="fileName"/> in <paramref name="workingDirectory"/>; captures its output.</summary>
    public static KernelProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        int timeoutMs)
    {
        var psi = new ProcessStartInfo(fileName) { WorkingDirectory = workingDirectory };
        foreach (string argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        int status = RunWithStartInfo(psi, out string stdout, out string stderr, out bool timedOut, timeoutMs);
        return new KernelProcessResult(status, timedOut, stdout, stderr);
    }

    /// <summary>
    /// Starts <paramref name="psi"/> with its output redirected and waits up to <paramref name="timeoutMs"/>; on a
    /// timeout the process tree is stopped and <c>124</c> is returned. Every child gets <c>DiffEngine_Disabled</c>,
    /// <c>CI</c> and <c>DOTNET_NOLOGO</c>, so that a test run never opens a diff viewer.
    /// </summary>
    public static int RunWithStartInfo(
        ProcessStartInfo psi,
        out string stdout,
        out string stderr,
        out bool timedOut,
        int timeoutMs = 120_000)
    {
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.Environment["DiffEngine_Disabled"] = "true";
        psi.Environment["CI"] = "true";
        psi.Environment["DOTNET_NOLOGO"] = "1";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {psi.FileName}.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            timedOut = true;
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            // smell-scan: ignore swallowed-exception -- the process may exit between the timeout and Kill, or a child
            // of it may refuse to stop; the caller already treats the run as timed out
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
            {
                Trace.WriteLine($"Could not kill {psi.FileName} after the timeout: {ex.Message}");
            }

            // The end of the process does not wait for the readers, and what it printed tells how far it came
            proc.WaitForExit(5_000);
            Task.WaitAll([stdoutTask, stderrTask], 5_000);
            stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
            stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
            return 124;
        }

        proc.WaitForExit();
        timedOut = false;
        stdout = stdoutTask.GetAwaiter().GetResult();
        stderr = stderrTask.GetAwaiter().GetResult();
        return proc.ExitCode;
    }

    /// <summary>Returns the JSON objects among the lines of <paramref name="stdout"/>, skipping the rest.</summary>
    public static List<JsonObject> ParseJsonLines(string stdout)
    {
        var events = new List<JsonObject>();
        foreach (Range range in stdout.AsSpan().Split('\n'))
        {
            ReadOnlySpan<char> line = stdout.AsSpan(range).Trim();
            if (line.Length < 2 || line[0] != '{' || line[^1] != '}')
            {
                continue;
            }

            try
            {
                if (JsonNode.Parse(line.ToString()) is JsonObject node)
                {
                    events.Add(node);
                }
            }
            // smell-scan: ignore swallowed-exception -- a console line that only looks like JSON is not an event; the
            // loop goes on with the next line
            catch (JsonException ex)
            {
                Trace.WriteLine($"Skipped a console line that is not JSON: {ex.Message}");
            }
        }

        return events;
    }

    /// <summary>Returns a string property, or <see langword="null"/> when it is missing or not a string.</summary>
    public static string? GetString(JsonObject node, string name) =>
        node[name] is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}
