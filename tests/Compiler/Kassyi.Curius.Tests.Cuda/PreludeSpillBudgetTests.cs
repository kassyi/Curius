using System.Diagnostics;
using System.Text;
using Kassyi.Curius.Compiler.Tasks;
using Kassyi.Curius.Compiler.Tasks.Helpers;
using Kassyi.Curius.Tests.Shared.Tasks;
using Microsoft.Build.Utilities;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// Compiles the CUDA prelude with nvcc (no GPU launch) and checks the register spill of its failure path against a
/// fixed budget, so that a change to the prelude that makes it spill shows up as a test failure, not only as a CURI5001
/// build warning of the modules that contain a recursive device function.
/// </summary>
/// <remarks>
/// [WHY] Sequential: the other tests of the compile tasks set and clear <c>CURIUS_TEST_NO_CUDA</c>, which would make
/// this compilation skip.
/// </remarks>
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Compiler)]
public sealed class PreludeSpillBudgetTests
{
    // The spill stores ptxas reports for __curius_trap_site in a module compiled with the call ABI
    private const int TrapSiteSpillBudgetBytes = 0;

    private const string TrapSiteFunction = "_Z18__curius_trap_site15CuriusErrorCodej";

    static PreludeSpillBudgetTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    // [WHY] A recursive device function makes ptxas compile every function that is not inlined with the call ABI, which
    // is when __curius_trap_site saved its return address on the stack (8 bytes) for the __syncwarp it called
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TrapSite_ModuleWithRecursiveFunction_StaysWithinSpillBudget()
    {
        Skip.If(Environment.GetEnvironmentVariable("CURIUS_TEST_NO_CUDA") == "1", "CURIUS_TEST_NO_CUDA=1 skips nvcc.");
        var directory = Path.Combine(Path.GetTempPath(), "curius-prelude-spill-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var engine = new MockBuildEngine();
            var runner = new RecordingProcessRunner();
            bool succeeded = CompileProbe(directory, engine, runner);

            Skip.If(engine.LoggedWarnings.Exists(static w => w.Contains("CUDA compiler (nvcc) was not found")),
                "nvcc is not available.");
            Assert.True(succeeded, string.Join(Environment.NewLine, engine.LoggedErrors));
            // [WHY] Read from the process output: ptxas writes its -v report to standard output on Windows, which the
            // task passes to the log only as a CURI5001 warning
            string ptxasOutput = runner.Output;
            Assert.True(TryReadSpillStores(ptxasOutput, TrapSiteFunction, out int spillStores),
                $"ptxas reported no properties for {TrapSiteFunction}:{Environment.NewLine}{ptxasOutput}");
            Assert.True(spillStores <= TrapSiteSpillBudgetBytes,
                $"{TrapSiteFunction} spills {spillStores} bytes; the budget is {TrapSiteSpillBudgetBytes}.");
            Assert.DoesNotContain(engine.LoggedWarnings, static w => w.Contains(TrapSiteFunction));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static bool CompileProbe(string directory, MockBuildEngine engine, RecordingProcessRunner runner)
    {
        var task = new CompileCudaToFatbinTask
        {
            BuildEngine = engine,
            ProcessRunner = runner,
            CudaSources = [new TaskItem(WriteProbeSource(directory))],
            OutputDirectory = directory,
            CombinedFatbinName = "probe",
            TargetArchitectures = CompileCudaToFatbinTask.DefaultTargetArchitectures
        };
        return task.Execute();
    }

    // Writes the probe (TestCases/Tasks/PreludeSpillProbe.cu) behind an #include of the repository's Prelude.cu and
    // returns its path
    private static string WriteProbeSource(string directory)
    {
        string prelude = RepositoryPaths.Combine(
            "src", "Compiler", "Kassyi.Curius.Compiler", "Resources", "Prelude.cu"
        );
        string probe = RoslynTestUtility.ReadTestCase("Tasks/PreludeSpillProbe.cu");
        string source = Path.Combine(directory, "probe.cu");
        File.WriteAllText(source, $"#include \"{prelude}\"\n{probe}");
        return source;
    }

    // Reads "<n> bytes spill stores" from the line after "Function properties for <function>"
    private static bool TryReadSpillStores(string ptxasOutput, string function, out int spillStores)
    {
        const string SpillStores = " bytes spill stores";
        spillStores = 0;
        string header = "Function properties for " + function;
        bool headerSeen = false;
        foreach (ReadOnlySpan<char> line in ptxasOutput.AsSpan().EnumerateLines())
        {
            if (!headerSeen)
            {
                headerSeen = line.TrimEnd().EndsWith(header, StringComparison.Ordinal);
                continue;
            }

            // "<n> bytes stack frame, <n> bytes spill stores, <n> bytes spill loads"
            int end = line.IndexOf(SpillStores, StringComparison.Ordinal);
            if (end < 0)
            {
                return false;
            }

            ReadOnlySpan<char> beforeEnd = line[..end];
            ReadOnlySpan<char> number = beforeEnd[(beforeEnd.LastIndexOf(' ') + 1)..];
            return int.TryParse(number, out spillStores);
        }

        return false;
    }

    // Runs the processes of the task and keeps their standard output and error
    private sealed class RecordingProcessRunner : IProcessRunner
    {
        private readonly StringBuilder _output = new();

        public string Output => _output.ToString();

        public ProcessResult Run(ProcessStartInfo startInfo, CancellationToken cancellationToken = default) =>
            Record(ProcessRunner.Default.Run(startInfo, cancellationToken));

        public async Task<ProcessResult> RunAsync(
            ProcessStartInfo startInfo,
            CancellationToken cancellationToken = default) =>
            Record(await ProcessRunner.Default.RunAsync(startInfo, cancellationToken));

        private ProcessResult Record(ProcessResult result)
        {
            lock (_output)
            {
                _output.AppendLine(result.StandardOutput).AppendLine(result.StandardError);
            }

            return result;
        }
    }
}
