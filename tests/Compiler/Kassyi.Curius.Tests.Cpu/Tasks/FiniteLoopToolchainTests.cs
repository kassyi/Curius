#nullable enable
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kassyi.Curius.Compiler.Tasks.Helpers;
using Kassyi.Curius.Compiler.Tasks.Toolchains;
using Microsoft.Build.Utilities;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Tasks;

/// <summary>
/// Builds an endless loop (<c>TestCases/Tasks/EndlessLoop.cpp</c>) with the flags of
/// <see cref="GccClangToolchain"/>, links and runs it. C# defines an endless loop, but C++ lets g++ and clang++
/// delete it at <c>-O2</c>; the program then returns 0 at once instead of running until its alarm ends it with exit
/// code 42.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Scenario(TestScenario.Boundary)]
public sealed class FiniteLoopToolchainTests
{
    private const int StillRunningExitCode = 42;

    static FiniteLoopToolchainTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    [SkippableTheory]
    [InlineData("g++")]
    [InlineData("clang++")]
    public void GccClangToolchain_EndlessLoop_KeepsRunning(string compiler)
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The program uses POSIX signals and is checked on Linux.");
        Skip.IfNot(RuntimeInformation.ProcessArchitecture == Architecture.X64, "Checked on x86-64 Linux.");

        var engine = new MockBuildEngine();
        var log = new TaskLoggingHelper(engine, nameof(FiniteLoopToolchainTests));
        var toolchain = new GccClangToolchain(ProcessRunner.Default, compiler);
        Skip.If(
            toolchain.PrepareEnvironment(["x64"], log) != ToolchainPreparationResult.Ready,
            compiler + " is not available.");

        var directory = Path.Combine(Path.GetTempPath(), "curius-endless-loop-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var source = Path.Combine(directory, "endless_loop.cpp");
            File.WriteAllText(source, RoslynTestUtility.ReadTestCase("Tasks/EndlessLoop.cpp"));
            var objectFile = Path.Combine(directory, "endless_loop.o");
            var executable = Path.Combine(directory, "endless_loop");

            Assert.True(
                toolchain.TryCompileToObject(source, objectFile, "x64", runsOnNativeStacks: false, log),
                string.Join(Environment.NewLine, engine.LoggedErrors));

            var link = ProcessRunner.Default.Run(
                new ProcessStartInfo(compiler, $"\"{objectFile}\" -o \"{executable}\""));
            Assert.True(link.ExitCode == 0, link.StandardError);

            // The program ends itself one second after it starts; the timeout ends it when its alarm does not arrive,
            // and Run then throws OperationCanceledException
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var run = ProcessRunner.Default.Run(new ProcessStartInfo(executable), timeout.Token);
            Assert.Equal(StillRunningExitCode, run.ExitCode);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
