#nullable enable
using System.Diagnostics;
using System.Globalization;
using FluentAssertions;

namespace Kassyi.Curius.Tests.Integration;

[Category(TestCategory.Compiler)]
public sealed class BuildProcessRunnerTests : IAsyncLifetime
{
    // Only ends a test that would never end: its processes do not start, or the runner does not return. A passing test
    // never waits for it, and no test checks how long anything takes, so a loaded machine cannot fail one.
    private static readonly TimeSpan s_hangLimit = TimeSpan.FromMinutes(2);

    private readonly List<int> _spawnedPids = [];
    private readonly List<string> _pidFiles = [];
    private readonly List<string> _otherFiles = [];
    private readonly CancellationTokenSource _timeoutCts = new(s_hangLimit);
    private Task<BuildResult>? _runnerTask;
    private Process? _child;
    private Process? _grandchild;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        // After a failed check the child may still run; let the runner kill it before the grandchild is looked up
        await _timeoutCts.CancelAsync();
        if (_runnerTask is not null)
        {
            await Task.WhenAny(_runnerTask, Task.Delay(TimeSpan.FromSeconds(10)));
        }

        _timeoutCts.Dispose();
        if (_child is { HasExited: false })
        {
            _child.Kill();
        }

        _child?.Dispose();
        _grandchild?.Dispose();
        CollectSpawnedPids();
        foreach (var pid in _spawnedPids)
        {
            KillProcessIfRunning(pid);
        }

        foreach (var file in _otherFiles)
        {
            File.Delete(file);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RunProcessAsync_ChildExitsWhileGrandchildHoldsOutputPipes_ThrowsTimeoutWithPartialOutputAndMetadata()
    {
        const string StdoutLine = "child-stdout-before-exit";
        const string StderrLine = "child-stderr-before-exit";
        var launcher = CreateGrandchildLauncher(StdoutLine, StderrLine);
        const string BinaryLogPath = "/tmp/test-normal-exit.binlog";

        var lines = new ExpectedLines(StdoutLine, StderrLine);
        _runnerTask = BuildProcessRunner.RunProcessAsync(
            launcher.StartInfo,
            commandLine: "test-build normal-exit",
            binaryLogPath: BinaryLogPath,
            limit: "hang limit of the test",
            outputDrainTimeout: TimeSpan.FromMilliseconds(300),
            lineReceived: lines.Receive,
            timeoutToken: _timeoutCts.Token
        );
        await WaitForLinesAsync(lines, _runnerTask);
        (_child, _grandchild) = OpenProcesses(launcher);

        // The grandchild holds the pipes and the lines have been read: only now let the child exit
        await File.WriteAllTextAsync(launcher.ReleaseFile, "");

        var exception = await CatchTimeoutAsync(
            _runnerTask,
            _child,
            _grandchild,
            hangMessage: "RunProcessAsync hung waiting for stdout/stderr EOF after child exit."
        );

        exception.Message.Should().Contain("test-build normal-exit");
        exception.Message.Should().Contain("reading its output did not finish");
        exception.Message.Should().Contain(BinaryLogPath);
        exception.Message.Should().Contain("Running build processes:");
        exception.Message.Should().Contain(StdoutLine);
        exception.Message.Should().Contain(StderrLine);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RunProcessAsync_ChildTimesOutAndSurvivingGrandchildHoldsOutputPipes_ThrowsTimeoutWithPartialOutput()
    {
        const string StdoutLine = "child-stdout-before-timeout";
        const string StderrLine = "child-stderr-before-timeout";
        var launcher = CreateGrandchildLauncher(StdoutLine, StderrLine);
        const string BinaryLogPath = "/tmp/test-timeout-path.binlog";

        var lines = new ExpectedLines(StdoutLine, StderrLine);
        _runnerTask = BuildProcessRunner.RunProcessAsync(
            launcher.StartInfo,
            commandLine: "test-build timeout-path",
            binaryLogPath: BinaryLogPath,
            limit: "cancelled by the test, or by its hang limit",
            outputDrainTimeout: TimeSpan.FromMilliseconds(300),
            lineReceived: lines.Receive,
            timeoutToken: _timeoutCts.Token
        );
        await WaitForLinesAsync(lines, _runnerTask);
        (_child, _grandchild) = OpenProcesses(launcher);

        // The grandchild holds the pipes and the lines have been read: only now time out
        await _timeoutCts.CancelAsync();

        var exception = await CatchTimeoutAsync(
            _runnerTask,
            _child,
            _grandchild,
            hangMessage: "RunProcessAsync hung waiting for stdout/stderr EOF after process kill."
        );

        exception.Message.Should().Contain("test-build timeout-path");
        exception.Message.Should().Contain("timed out after");
        exception.Message.Should().Contain(BinaryLogPath);
        exception.Message.Should().Contain("Running build processes at the timeout:");
        exception.Message.Should().Contain(StdoutLine);
        exception.Message.Should().Contain(StderrLine);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RunProcessAsync_ChildOutlivesTimeout_ThrowsTimeoutWithLimit()
    {
        // The child outlives the hang limit, so only the timeout can end it, however long its startup takes
        var childPidFile = Path.Combine(Path.GetTempPath(), $"curius-child-{Guid.NewGuid():N}.pid");
        _otherFiles.Add(childPidFile);
        var startInfo = CreateNodeStartInfo(
            "require('fs').writeFileSync(process.argv[1], String(process.pid)); setTimeout(() => {}, 600000);",
            childPidFile
        );

        _runnerTask = BuildProcessRunner.RunProcessAsync(
            startInfo,
            commandLine: "test-build never-exits",
            binaryLogPath: "/tmp/test-never-exits.binlog",
            timeout: TimeSpan.FromMilliseconds(500),
            outputDrainTimeout: TimeSpan.FromSeconds(5)
        );

        var completed = await Task.WhenAny(_runnerTask, Task.Delay(s_hangLimit));
        _child = TryOpenProcess(childPidFile);
        var childRuns = _child is { HasExited: false };
        Assert.True(
            ReferenceEquals(_runnerTask, completed),
            $"RunProcessAsync did not return within {s_hangLimit.TotalSeconds} s (child still runs: {childRuns})."
        );

        var exception = await Assert.ThrowsAsync<TimeoutException>(async () => await _runnerTask);
        Assert.False(childRuns, "RunProcessAsync returned while the child was still running.");
        exception.Message.Should().Contain("Build process 'test-build never-exits' timed out after");
        exception.Message.Should().Contain(
            $"(limit {0.5} s, override with {BuildProcessRunner.TimeoutEnvironmentVariable})"
        );
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task RunProcessAsync_ChildExitsAndClosesOutputPipes_ReturnsExitCodeAndCompleteOutput()
    {
        var startInfo = CreateNodeStartInfo(
            "console.log('line-out-1'); console.log('line-out-2'); console.error('line-err-1'); process.exit(7);"
        );

        // The drain clock starts when the child has exited, so only the hang limit includes its startup
        var result = await BuildProcessRunner.RunProcessAsync(
            startInfo,
            commandLine: "test-build clean-exit",
            binaryLogPath: "/tmp/test-clean-exit.binlog",
            timeout: s_hangLimit,
            outputDrainTimeout: TimeSpan.FromSeconds(5)
        );

        result.ExitCode.Should().Be(7);
        result.Stdout.Should().Contain("line-out-1");
        result.Stdout.Should().Contain("line-out-2");
        result.Stderr.Should().Contain("line-err-1");
    }

    private static async Task WaitForLinesAsync(ExpectedLines lines, Task<BuildResult> runnerTask)
    {
        var completed = await Task.WhenAny(lines.Arrived, runnerTask);
        if (ReferenceEquals(completed, runnerTask))
        {
            var result = await runnerTask;
            Assert.Fail($"The child exited with code {result.ExitCode} before it wrote its lines.\n" +
                $"STDOUT:\n{result.Stdout}\nSTDERR:\n{result.Stderr}");
        }
    }

    // Checks states, not times: the runner returned, the child is gone, and the grandchild still holds the pipes
    private static async Task<TimeoutException> CatchTimeoutAsync(
        Task<BuildResult> runnerTask,
        Process child,
        Process grandchild,
        string hangMessage)
    {
        var completed = await Task.WhenAny(runnerTask, Task.Delay(s_hangLimit));
        Assert.True(
            ReferenceEquals(runnerTask, completed),
            $"{hangMessage} It did not return within {s_hangLimit.TotalSeconds} s " +
            $"(child exited: {child.HasExited}, grandchild exited: {grandchild.HasExited})."
        );

        var exception = await Assert.ThrowsAsync<TimeoutException>(async () => await runnerTask);
        Assert.True(child.HasExited, "RunProcessAsync returned while the child was still running.");
        Assert.False(grandchild.HasExited, "The grandchild has exited, so nothing held the output pipes open.");
        return exception;
    }

    private static (Process Child, Process Grandchild) OpenProcesses(GrandchildLauncher launcher)
    {
        var childPid = int.Parse(File.ReadAllText(launcher.ChildPidFile), CultureInfo.InvariantCulture);
        var grandchildPid = int.Parse(File.ReadAllText(launcher.GrandchildPidFile), CultureInfo.InvariantCulture);
        return (Process.GetProcessById(childPid), Process.GetProcessById(grandchildPid));
    }

    // Null when the process has ended, or was killed before it could write the file
    private static Process? TryOpenProcess(string pidFile)
    {
        if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile), CultureInfo.InvariantCulture, out var pid))
        {
            return null;
        }

        try
        {
            return Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // The child writes its two lines once the grandchild holds the pipes, then runs until the release file exists
    private GrandchildLauncher CreateGrandchildLauncher(string stdoutLine, string stderrLine)
    {
        // Spawn the sleeping grandchild through an intermediate node process that exits right away, so that
        // process.Kill(entireProcessTree: true) on the outer child cannot walk the dead intermediate process to reach
        // the grandchild, while the grandchild still inherits the redirected stdout and stderr file descriptors (1, 2).
        var pathPrefix = Path.Combine(Path.GetTempPath(), $"curius-grandchild-{Guid.NewGuid():N}");
        var pidFile = pathPrefix + ".pid";
        var childPidFile = pathPrefix + ".child.pid";
        var releaseFile = pathPrefix + ".release";
        const string InnerScript =
            "const { spawn } = require('child_process');" +
            "const fs = require('fs');" +
            "const g = spawn(process.execPath, ['-e', 'setTimeout(() => {}, 600000)'], " +
            "{ detached: true, stdio: ['ignore', 1, 2] });" +
            "g.unref();" +
            "fs.writeFileSync(process.argv[1], String(g.pid));";

        const string OuterScript =
            "const { spawn } = require('child_process');" +
            "const fs = require('fs');" +
            "const [, pidFile, innerScript, stdoutLine, stderrLine, releaseFile, childPidFile] = process.argv;" +
            "fs.writeFileSync(childPidFile, String(process.pid));" +
            "const mid = spawn(process.execPath, ['-e', innerScript, pidFile], { stdio: ['ignore', 1, 2] });" +
            "mid.on('exit', code => {" +
            "  if (code !== 0) process.exit(1);" +
            "  process.stdout.write(stdoutLine + '\\n');" +
            "  process.stderr.write(stderrLine + '\\n');" +
            "  setInterval(() => { if (fs.existsSync(releaseFile)) process.exit(0); }, 10);" +
            "  setTimeout(() => process.exit(1), 600000);" +
            "});";

        _pidFiles.Add(pidFile);
        _otherFiles.AddRange([releaseFile, childPidFile]);
        var startInfo = CreateNodeStartInfo(
            OuterScript,
            pidFile,
            InnerScript,
            stdoutLine,
            stderrLine,
            releaseFile,
            childPidFile
        );
        return new GrandchildLauncher(startInfo, childPidFile, pidFile, releaseFile);
    }

    private static ProcessStartInfo CreateNodeStartInfo(string script, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "-e", script }
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private void CollectSpawnedPids()
    {
        foreach (var pidFile in _pidFiles)
        {
            TryRecordPidFromFile(pidFile);
        }
    }

    private void TryRecordPidFromFile(string pidFile)
    {
        try
        {
            if (!File.Exists(pidFile))
            {
                return;
            }

            var text = File.ReadAllText(pidFile).AsSpan().Trim();
            if (int.TryParse(text, out var pid))
            {
                _spawnedPids.Add(pid);
            }

            File.Delete(pidFile);
        }
        catch (IOException ex)
        {
            Console.WriteLine($"Failed to read or delete PID file '{pidFile}': {ex.Message}");
        }
    }

    private static void KillProcessIfRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit(5_000);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            Console.WriteLine($"Process {pid} already exited: {ex.Message}");
        }
    }

    private sealed record GrandchildLauncher(
        ProcessStartInfo StartInfo,
        string ChildPidFile,
        string GrandchildPidFile,
        string ReleaseFile);

    // Completes when the runner has read every expected line, from either pipe
    private sealed class ExpectedLines(params string[] lines)
    {
        private readonly Lock _sync = new();
        private readonly HashSet<string> _missing = [.. lines];
        private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Arrived => _arrived.Task;

        public void Receive(string line)
        {
            lock (_sync)
            {
                if (_missing.Remove(line) && _missing.Count == 0)
                {
                    _arrived.SetResult();
                }
            }
        }
    }
}
