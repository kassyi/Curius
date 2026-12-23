#nullable enable
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Compiler.Tasks;
using Kassyi.Curius.Compiler.Tasks.Helpers;
using Kassyi.Curius.Compiler.Tasks.Toolchains;
using Kassyi.Curius.Runtime.Aot;
using Microsoft.Build.Utilities;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Tasks;

/// <summary>
/// Builds small native modules with the real clang-cl (<see cref="ClangClToolchain"/>), loads them and checks what the
/// flags promise: no FMA contraction, the instruction level, the OpenMP runtime next to the module, the CPU level
/// guard, endless loops that stay and the error on a goto over an initialization. Skipped when clang-cl is not
/// installed, except on CI (<c>CI=true</c>), where its absence fails the test.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Platform(TestPlatform.Windows)]
public sealed class ClangClToolchainExecutionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "curius-clang-cl-" + Path.GetRandomFileName());
    private readonly BuildLog _build;
    private readonly List<IntPtr> _handles = [];

    static ClangClToolchainExecutionTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    public ClangClToolchainExecutionTests()
    {
        Directory.CreateDirectory(_directory);
        _build = new BuildLog();
    }

    public void Dispose()
    {
        foreach (var handle in _handles)
        {
            NativeLibrary.Free(handle);
        }

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The OpenMP runtime may still be mapped into the process; the temp folder is left for the OS to clean
            Trace.WriteLine($"Could not delete '{_directory}': {ex.Message}");
        }
    }

    // [WHY] The runtime loads the MSBuild types that a method creates when it compiles the method, before the static
    // constructor that registers MSBuild runs. The constructor of the test class must therefore not create them itself:
    // it would fail whenever no other test class has registered MSBuild yet.
    private sealed class BuildLog
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public BuildLog()
        {
            Engine = new MockBuildEngine();
            Log = new TaskLoggingHelper(Engine, nameof(ClangClToolchainExecutionTests));
        }

        public MockBuildEngine Engine { get; }

        public TaskLoggingHelper Log { get; }
    }

    private ClangClToolchain RequireToolchain(NativeInstructionSet set)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "clang-cl builds the native module on Windows only.");
        Skip.IfNot(RuntimeInformation.ProcessArchitecture == Architecture.X64, "clang-cl builds x64 only.");
        var toolchain = new ClangClToolchain(ProcessRunner.Default, set);
        var prepared = toolchain.PrepareEnvironment(["x64"], _build.Log);
        if (prepared != ToolchainPreparationResult.Ready)
        {
            var message = "clang-cl with Visual Studio is not available: " + string.Join(" ", _build.Engine.LoggedErrors);
            Assert.False(Environment.GetEnvironmentVariable("CI") == "true", message);
            Skip.If(true, message);
        }

        return toolchain;
    }

    // A test that runs what it built needs a CPU that runs x86-64-v3 code; the compile-only tests run on any x64 CPU
    private static void RequireV3Cpu() =>
        Skip.If(
            NativeModuleCpuLevel.GetMissingFeatures("x86-64-v3", CpuFeatureWords.Read()).Length != 0,
            "This CPU does not support x86-64-v3.");

    private string Build(ClangClToolchain toolchain, string testCase)
    {
        var source = Path.Combine(_directory, "probe.cpp");
        File.WriteAllText(source, RoslynTestUtility.ReadTestCase(testCase));
        var library = Path.Combine(_directory, "probe.dll");
        // The OpenMP runtime goes next to the module, as the build does
        foreach (var runtime in toolchain.RuntimeLibraries)
        {
            File.Copy(runtime, Path.Combine(_directory, Path.GetFileName(runtime)), overwrite: true);
        }

        Assert.True(
            toolchain.TryCompileCppToSharedLibrary(source, library, "x64", runsOnNativeStacks: false, _build.Log),
            string.Join(Environment.NewLine, _build.Engine.LoggedErrors));
        return library;
    }

    private IntPtr Load(string library)
    {
        var handle = NativeLibrary.Load(library);
        _handles.Add(handle);
        return handle;
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public unsafe void ClangClToolchain_V3Module_RunsWithoutContraction()
    {
        RequireV3Cpu();
        var toolchain = RequireToolchain(NativeInstructionSet.X8664V3);
        var library = Build(toolchain, "Tasks/ClangClProbe.cpp");

        var libompLoadedBefore = FindLibomp() is not null;
        var handle = Load(library);
        var mulAdd = (delegate* unmanaged<double, double, double, double>)NativeLibrary.GetExport(handle, "CuriusMulAdd");
        var avx2 = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "CuriusCompiledWithAvx2");
        var sum = (delegate* unmanaged<int, long>)NativeLibrary.GetExport(handle, "CuriusOpenMpSum");

        // 0.1 * 10 rounds to 1.0 before the -1; an FMA would give 5.55e-17
        Assert.Equal(0.0, mulAdd(0.1, 10.0, -1.0));
        Assert.Equal(1, avx2());
        Assert.Equal(5153045184L, sum(100000));
        Assert.Equal("x86-64-v3", NativeModuleCpuLevel.ReadRequiredLevel(File.ReadAllBytes(library)));
        // The OpenMP runtime of the module comes from its folder, unless a build of this test run loaded one already
        var libomp = FindLibomp();
        Assert.NotNull(libomp);
        if (!libompLoadedBefore)
        {
            Assert.StartsWith(_directory, libomp.FileName, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static ProcessModule? FindLibomp() =>
        Process.GetCurrentProcess().Modules
            .Cast<ProcessModule>()
            .FirstOrDefault(static m => string.Equals(m.ModuleName, "libomp.dll", StringComparison.OrdinalIgnoreCase));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public unsafe void ClangClToolchain_V4Module_HasV4Section()
    {
        Skip.If(
            NativeModuleCpuLevel.GetMissingFeatures("x86-64-v4", CpuFeatureWords.Read()).Length != 0,
            "This CPU does not support x86-64-v4.");
        var toolchain = RequireToolchain(NativeInstructionSet.X8664V4);
        var library = Build(toolchain, "Tasks/ClangClProbe.cpp");

        var handle = Load(library);
        var avx512 = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "CuriusCompiledWithAvx512");

        Assert.Equal(1, avx512());
        Assert.Equal("x86-64-v4", NativeModuleCpuLevel.ReadRequiredLevel(File.ReadAllBytes(library)));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void ClangClToolchain_RawCpuWords_MatchTheManagedRead()
    {
        RequireV3Cpu();
        var toolchain = RequireToolchain(NativeInstructionSet.X8664V3);
        var handle = Load(Build(toolchain, "Tasks/ClangClProbe.cpp"));
        var cpuidWords = (delegate* unmanaged<uint*, void>)NativeLibrary.GetExport(handle, "CuriusCpuidWords");
        var raw = stackalloc uint[5];

        cpuidWords(raw);
        var managed = CpuFeatureWords.Read();

        // Leaf 7 EBX is nonzero on any CPU that runs a v3 module, so a read of the wrong register differs
        Assert.NotEqual(0u, raw[1]);
        Assert.Equal(raw[0], managed.Leaf1Ecx);
        Assert.Equal(raw[1], managed.Leaf7Ebx);
        Assert.Equal(raw[2], managed.Ext1Ecx);
        // GetEnabledXStateFeatures may report more components than the low byte XGETBV(0) returns here
        Assert.Equal(raw[3] & 0xE6u, (uint)managed.Xcr0 & 0xE6u);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void ClangClToolchain_GuardTable_MatchesFeatureRows()
    {
        RequireV3Cpu();
        var toolchain = RequireToolchain(NativeInstructionSet.X8664V3);
        var handle = Load(Build(toolchain, "Tasks/ClangClProbe.cpp"));
        var satisfied = (delegate* unmanaged<uint, uint, uint, uint, ulong, int>)NativeLibrary.GetExport(
            handle, "__curius_cpu_level_satisfied");
        const uint V3Leaf1 = 0x38d83201u, V3Leaf7 = 0x128u, Ext1 = 0x21u, V4Leaf7 = 0xd0030128u;
        var rows = new (string Name, uint Level, uint L1, uint L7, uint E1, ulong X, int Expected)[]
        {
            ("v3 exact", 3, V3Leaf1, V3Leaf7, Ext1, 0x6, 1),
            ("v3 without AVX2", 3, V3Leaf1, V3Leaf7 & ~(1u << 5), Ext1, 0x6, 0),
            ("v3 without FMA", 3, V3Leaf1 & ~(1u << 12), V3Leaf7, Ext1, 0x6, 0),
            ("v3 without MOVBE", 3, V3Leaf1 & ~(1u << 22), V3Leaf7, Ext1, 0x6, 0),
            ("v3 without LZCNT", 3, V3Leaf1, V3Leaf7, Ext1 & ~(1u << 5), 0x6, 0),
            ("v3 without OS AVX state", 3, V3Leaf1, V3Leaf7, Ext1, 0x2, 0),
            ("v3 on a v4 CPU", 3, 0xffffffffu, 0xffffffffu, 0xffffffffu, ~0UL, 1),
            ("v4 on a v3 CPU", 4, V3Leaf1, V3Leaf7, Ext1, 0x6, 0),
            ("v4 exact", 4, V3Leaf1, V4Leaf7, Ext1, 0xe6, 1),
            ("v4 without ZMM state", 4, V3Leaf1, V4Leaf7, Ext1, 0x66, 0),
            ("v4 without AVX512VL", 4, V3Leaf1, V4Leaf7 & ~(1u << 31), Ext1, 0xe6, 0)
        };

        foreach (var row in rows)
        {
            var native = satisfied(row.Level, row.L1, row.L7, row.E1, row.X);
            var managed = NativeModuleCpuLevel.GetMissingFeatures(
                row.Level == 3 ? "x86-64-v3" : "x86-64-v4", new CpuFeatureWords(row.L1, row.L7, row.E1, row.X)).Length == 0;
            Assert.True(native == row.Expected, $"native guard, row '{row.Name}'");
            Assert.True(managed == (row.Expected == 1), $"managed check, row '{row.Name}'");
        }

        // Every feature of the managed table, cleared alone from a CPU that has all of v4: the native guard must
        // refuse exactly the levels that need it
        var allV4 = new CpuFeatureWords(V3Leaf1, V4Leaf7, Ext1, 0xe6);
        foreach (var feature in Kassyi.Curius.Tests.Cpu.Core.NativeModuleCpuLevelTests.FeatureRows)
        {
            var name = (string)feature[0];
            var broken = Kassyi.Curius.Tests.Cpu.Core.NativeModuleCpuLevelTests.Clear(allV4, (int)feature[1], (ulong)feature[2]);
            var needsV4Only = (int)feature[3] == 4;
            Assert.True(
                satisfied(3, broken.Leaf1Ecx, broken.Leaf7Ebx, broken.Ext1Ecx, broken.Xcr0) == (needsV4Only ? 1 : 0),
                $"native guard, v3 without {name}");
            Assert.True(
                satisfied(4, broken.Leaf1Ecx, broken.Leaf7Ebx, broken.Ext1Ecx, broken.Xcr0) == 0,
                $"native guard, v4 without {name}");
        }
    }

    // C# defines an endless loop, but C++ lets clang-cl delete it at /O2; the program then returns 0 at once instead of
    // running until its watchdog thread ends it with exit code 42
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ClangClToolchain_EndlessLoop_KeepsRunning()
    {
        const int StillRunningExitCode = 42;
        RequireV3Cpu();
        var toolchain = RequireToolchain(NativeInstructionSet.X8664V3);
        var source = Path.Combine(_directory, "endless.cpp");
        File.WriteAllText(source, RoslynTestUtility.ReadTestCase("Tasks/ClangClEndlessLoop.cpp"));
        var objectFile = Path.Combine(_directory, "endless.obj");
        var executable = Path.Combine(_directory, "endless.exe");
        foreach (var runtime in toolchain.RuntimeLibraries)
        {
            File.Copy(runtime, Path.Combine(_directory, Path.GetFileName(runtime)), overwrite: true);
        }

        Assert.True(
            toolchain.TryCompileToObject(source, objectFile, "x64", runsOnNativeStacks: false, _build.Log),
            string.Join(Environment.NewLine, _build.Engine.LoggedErrors));
        var linkInfo = new ProcessStartInfo(
            toolchain.GetCompilerIdentity("x64").Path,
            $"/nologo /openmp -fuse-ld=link \"{objectFile}\" /Fe:\"{executable}\"");
        foreach (var (name, value) in toolchain.GetEnvironmentVariables("x64") ?? [])
        {
            linkInfo.Environment[name] = value;
        }

        var link = ProcessRunner.Default.Run(linkInfo);
        Assert.True(link.ExitCode == 0, link.StandardOutput + link.StandardError);

        // The timeout ends the program when its watchdog does not; Run then throws OperationCanceledException
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var run = ProcessRunner.Default.Run(new ProcessStartInfo(executable), timeout.Token);
        Assert.Equal(StillRunningExitCode, run.ExitCode);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_GotoOverInitialization_FailsToCompile()
    {
        var toolchain = RequireToolchain(NativeInstructionSet.X8664V3);
        var source = Path.Combine(_directory, "goto.cpp");
        File.WriteAllText(source, RoslynTestUtility.ReadTestCase("Tasks/ClangClGotoOverInitialization.cpp"));

        var compiled = toolchain.TryCompileToObject(
            source, Path.Combine(_directory, "goto.obj"), "x64", runsOnNativeStacks: false, _build.Log);

        Assert.False(compiled);
        Assert.Contains(_build.Engine.LoggedErrors, static e => e.Contains("microsoft-goto", StringComparison.Ordinal));
    }
}
