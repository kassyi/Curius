#nullable enable
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kassyi.Curius.Compiler.Tasks;
using Kassyi.Curius.Compiler.Tasks.Toolchains;
using Microsoft.Build.Utilities;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Tasks;

/// <summary>
/// The command lines and the diagnostics of <see cref="ClangClToolchain"/>, checked with a fake process runner (any
/// OS): the flags, the CPU level guard, the search for clang-cl and the property combination table of the task.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Compiler)]
[Scenario(TestScenario.HappyPath)]
public class ClangClToolchainTests
{
    // Written out again: a change of the toolchain's constant must be a change here as well
    private const string TargetFlags = "--no-default-config --target=x86_64-pc-windows-msvc -m64";

    static ClangClToolchainTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    private static bool IsClangClCompile(ProcessStartInfo info) =>
        info.FileName.EndsWith("clang-cl.exe", StringComparison.OrdinalIgnoreCase) &&
        !info.Arguments.Contains("--version", StringComparison.Ordinal);

    private static ProcessStartInfo[] ClangClCalls(CompileTaskTestContext ctx) =>
        ctx.Runner.Invocations.Where(IsClangClCompile).ToArray();

    private static TaskLoggingHelper CreateLog(CompileTaskTestContext ctx) => new(ctx.BuildEngine, "test");

    // Compiles one source and links its object with the toolchain directly (the task picks the host architecture,
    // which is not x64 on every machine that runs these tests)
    private static bool CompileAndLink(CompileTaskTestContext ctx, ClangClToolchain toolchain, string objectDir)
    {
        var log = CreateLog(ctx);
        Assert.Equal(ToolchainPreparationResult.Ready, toolchain.PrepareEnvironment(["x64"], log));
        var source = ctx.CreateDummySource("kernel.cpp", "// source");
        var obj = Path.Combine(objectDir, "kernel.obj");
        return toolchain.TryCompileToObject(source, obj, "x64", runsOnNativeStacks: false, log) &&
               toolchain.TryLinkSharedLibrary(
                   [obj], Path.Combine(ctx.TempDir, "mod_x64.dll"), "x64", runsOnNativeStacks: false, log);
    }

    [Theory]
    [InlineData(NativeInstructionSet.X8664)]
    [InlineData(NativeInstructionSet.X8664V3)]
    [InlineData(NativeInstructionSet.X8664V4)]
    public void ClangClToolchain_CompileArguments_HaveFpContractOffAndLevel(NativeInstructionSet set)
    {
        using var ctx = new CompileTaskTestContext();
        var toolchain = ctx.CreateClangClToolchain(set);

        var args = toolchain.BuildCompileObjectArguments("a.cpp", "a.obj", "x64", runsOnNativeStacks: false);

        foreach (var flag in new[]
                 {
                     "/clang:-ffp-contract=off", "/clang:-fno-strict-aliasing", "/clang:-fno-finite-loops",
                     "/clang:-Werror=microsoft-goto",
                     "/clang:-Wno-braced-scalar-init", "/clang:-Wno-unused-value", "/clang:-Wno-switch-bool",
                     "/clang:-Wno-parentheses", "/O2", "/openmp", "/EHs"
                 })
        {
            Assert.Contains(flag, args, StringComparison.Ordinal);
        }

        Assert.StartsWith(TargetFlags + " /c ", args, StringComparison.Ordinal);
        Assert.DoesNotContain("/Zc:preprocessor", args, StringComparison.Ordinal);
        Assert.DoesNotContain("/we4533", args, StringComparison.Ordinal);
        // The bare form is ignored by clang-cl; only the /clang: spelling reaches the compiler
        Assert.DoesNotContain(" -ffp-contract=off", args, StringComparison.Ordinal);
        Assert.Equal(set == NativeInstructionSet.X8664V3, args.Contains("/clang:-march=x86-64-v3", StringComparison.Ordinal));
        Assert.Equal(set == NativeInstructionSet.X8664V4, args.Contains("/clang:-march=x86-64-v4", StringComparison.Ordinal));
        Assert.Equal(set == NativeInstructionSet.X8664, !args.Contains("-march", StringComparison.Ordinal));
    }

    [Fact]
    public void ClangClToolchain_LinkAtV3_AddsGuardObjectAndEntry()
    {
        using var ctx = new CompileTaskTestContext();
        var objDir = Path.Combine(ctx.TempDir, "objs");

        Assert.True(CompileAndLink(ctx, ctx.CreateClangClToolchain(), objDir), string.Join("\n", ctx.BuildEngine.LoggedErrors));

        var calls = ClangClCalls(ctx);
        var guard = Assert.Single(calls, c => c.Arguments.Contains("curius-cpu-guard.cpp", StringComparison.Ordinal));
        Assert.Contains("/GS-", guard.Arguments, StringComparison.Ordinal);
        Assert.Contains("/EHs-", guard.Arguments, StringComparison.Ordinal);
        Assert.Contains("/DCURIUS_REQUIRED_LEVEL=3", guard.Arguments, StringComparison.Ordinal);
        Assert.StartsWith(TargetFlags + " /c ", guard.Arguments, StringComparison.Ordinal);
        // The guard runs before the CPU is known to support more than the baseline
        Assert.DoesNotContain("-march", guard.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("/arch", guard.Arguments, StringComparison.Ordinal);
        var link = Assert.Single(calls, c => c.Arguments.Contains("/LD", StringComparison.Ordinal));
        Assert.StartsWith(TargetFlags + " /nologo /LD ", link.Arguments, StringComparison.Ordinal);
        Assert.Contains("-fuse-ld=link", link.Arguments, StringComparison.Ordinal);
        Assert.Contains("curius-cpu-guard-v3.obj", link.Arguments, StringComparison.Ordinal);
        Assert.Contains("/ENTRY:__curius_dll_entry", link.Arguments, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(objDir, "curius-cpu-guard.cpp")));
    }

    [Fact]
    public void ClangClToolchain_LinkAtBaseline_HasNoGuard()
    {
        using var ctx = new CompileTaskTestContext();

        Assert.True(
            CompileAndLink(ctx, ctx.CreateClangClToolchain(NativeInstructionSet.X8664), Path.Combine(ctx.TempDir, "o")),
            string.Join("\n", ctx.BuildEngine.LoggedErrors));

        var calls = ClangClCalls(ctx);
        Assert.DoesNotContain(calls, c => c.Arguments.Contains("curius-cpu-guard", StringComparison.Ordinal));
        var link = Assert.Single(calls, c => c.Arguments.Contains("/LD", StringComparison.Ordinal));
        Assert.DoesNotContain("/ENTRY", link.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void ClangClToolchain_SecondBuildWithSameGuard_DoesNotRecompileGuard()
    {
        using var ctx = new CompileTaskTestContext();
        var objDir = Path.Combine(ctx.TempDir, "objs");
        var log = CreateLog(ctx);
        var v3 = ctx.CreateClangClToolchain();
        Assert.True(CompileAndLink(ctx, v3, objDir));
        Assert.Single(ClangClCalls(ctx), c => c.Arguments.Contains("curius-cpu-guard.cpp", StringComparison.Ordinal));

        Assert.True(v3.TryLinkSharedLibrary([Path.Combine(objDir, "kernel.obj")], Path.Combine(ctx.TempDir, "mod_x64.dll"), "x64", runsOnNativeStacks: false, log));
        Assert.Single(ClangClCalls(ctx), c => c.Arguments.Contains("curius-cpu-guard.cpp", StringComparison.Ordinal));

        var v4 = ctx.CreateClangClToolchain(NativeInstructionSet.X8664V4);
        Assert.Equal(ToolchainPreparationResult.Ready, v4.PrepareEnvironment(["x64"], log));
        Assert.True(v4.TryLinkSharedLibrary([Path.Combine(objDir, "kernel.obj")], Path.Combine(ctx.TempDir, "mod_x64.dll"), "x64", runsOnNativeStacks: false, log));
        Assert.True(File.Exists(Path.Combine(objDir, "curius-cpu-guard-v4.obj")));
        Assert.Equal(2, ClangClCalls(ctx).Count(c => c.Arguments.Contains("curius-cpu-guard.cpp", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("compile", "kernel.cpp")]
    [InlineData("guard compile", "curius-cpu-guard.cpp")]
    [InlineData("link", "/LD")]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_StepFails_ErrorNamesTheStep(string step, string failingArgument)
    {
        using var ctx = new CompileTaskTestContext();
        ctx.Runner.OnRun = (info, _) =>
        {
            if (IsClangClCompile(info))
            {
                ctx.Runner.NextExitCode = info.Arguments.Contains(failingArgument, StringComparison.Ordinal) ? 1 : 0;
            }
        };

        var succeeded = CompileAndLink(ctx, ctx.CreateClangClToolchain(), Path.Combine(ctx.TempDir, "objs"));

        Assert.False(succeeded);
        Assert.Contains(ctx.BuildEngine.LoggedErrors, e => e.StartsWith($"clang-cl {step} failed with exit code 1", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_NoClangCl_LogsCURI5007WithProbedPaths()
    {
        using var ctx = new CompileTaskTestContext();
        var missing = Path.Combine(ctx.TempDir, "nowhere", "clang-cl.exe");
        var toolchain = new ClangClToolchain(ctx.Runner, NativeInstructionSet.X8664V3, missing, true, ctx.FakeVswherePath);

        var result = toolchain.PrepareEnvironment(["x64"], CreateLog(ctx));

        Assert.Equal(ToolchainPreparationResult.Failed, result);
        Assert.Contains("CURI5007", ctx.BuildEngine.LoggedErrorCodes);
        var error = Assert.Single(ctx.BuildEngine.LoggedErrors);
        // An override is the only place searched: no other candidate is in the list
        Assert.Contains($"Probed: {missing} (not found). ", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("error: static assertion failed: error STL1000: Unexpected compiler version, expected Clang 22 or newer.", true)]
    [InlineData("error: use of undeclared identifier 'x'", false)]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_CompileFails_LogsCURI5007OnlyWhenTheStlRejectsTheCompiler(string output, bool tooOld)
    {
        using var ctx = new CompileTaskTestContext();
        ctx.Runner.OnRun = (info, _) =>
        {
            if (IsClangClCompile(info))
            {
                ctx.Runner.NextExitCode = 1;
                ctx.Runner.NextStandardError = output;
            }
        };

        Assert.False(CompileAndLink(ctx, ctx.CreateClangClToolchain(), Path.Combine(ctx.TempDir, "objs")));

        Assert.Equal(tooOld, ctx.BuildEngine.LoggedErrorCodes.Contains("CURI5007"));
        Assert.Contains(output, ctx.BuildEngine.LoggedErrors);
    }

    [Theory]
    [InlineData(false, true, @"no bin\libomp.dll")]
    [InlineData(true, false, @"no lib\libomp.lib")]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_NoOpenMpRuntime_ReportsMissingLibomp(bool withDll, bool withLib, string reason)
    {
        using var ctx = new CompileTaskTestContext();
        var path = ctx.CreateFakeLlvm(withDll, withLib);
        var toolchain = ctx.CreateClangClToolchain(clangClPath: path);

        var result = toolchain.PrepareEnvironment(["x64"], CreateLog(ctx));

        Assert.Equal(ToolchainPreparationResult.Failed, result);
        Assert.Contains("CURI5007", ctx.BuildEngine.LoggedErrorCodes);
        Assert.Contains(reason, Assert.Single(ctx.BuildEngine.LoggedErrors), StringComparison.Ordinal);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_NoMsvcEnvironment_WarnsCURI5008AndSkips()
    {
        Skip.If(RuntimeInformation.ProcessArchitecture == Architecture.Arm64, "The task builds x64 only with clang-cl.");
        using var ctx = new CompileTaskTestContext();
        var toolchain = new ClangClToolchain(
            ctx.Runner, NativeInstructionSet.X8664V3, ctx.CreateFakeLlvm(), true,
            Path.Combine(ctx.TempDir, "nowhere", "vswhere.exe"));
        ctx.Runner.OverrideVswhere = true;
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = ctx.CreateCppTask(["kernel.cpp"], toolchain);

        Assert.True(task.Execute());

        Assert.Contains("CURI5008", ctx.BuildEngine.LoggedWarningCodes);
        Assert.Empty(ClangClCalls(ctx));
        Assert.Empty(task.OutputDlls);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_Arm64Target_LogsErrorAndFails()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateClangClToolchain());
        task.CuriusMultiTarget = true;

        Assert.False(task.Execute());

        Assert.Contains(
            "CuriusNativeCompiler=ClangCl builds native CPU kernels for x64 only, not for arm64. Remove CuriusMultiTarget if it is set, or use CuriusNativeCompiler=Msvc.",
            ctx.BuildEngine.LoggedErrors);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CompileCppToNativeTask_ClangClWithSanitizers_LogsErrorAndFails()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateClangClToolchain());
        task.CuriusNativeSanitizers = "Address";

        Assert.False(task.Execute());

        Assert.Contains(
            "CuriusNativeSanitizers is not supported with CuriusNativeCompiler=ClangCl yet. Build the sanitized variant with CuriusNativeCompiler=Msvc.",
            ctx.BuildEngine.LoggedErrors);
    }

    [SkippableFact]
    public void CompileCppToNativeTask_ClangCl_ReturnsTheOpenMpRuntimeOfTheInstallation()
    {
        Skip.If(RuntimeInformation.ProcessArchitecture == Architecture.Arm64, "The task builds x64 only with clang-cl.");
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var llvm = ctx.CreateFakeLlvm();
        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateClangClToolchain(NativeInstructionSet.X8664, llvm));

        Assert.True(task.Execute(), string.Join("\n", ctx.BuildEngine.LoggedErrors));

        // The same path for every project, or publish finds two files for one target path
        var item = Assert.Single(task.OutputRuntimeLibraries);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(llvm) ?? string.Empty, "libomp.dll"), item.ItemSpec);
        Assert.False(File.Exists(Path.Combine(ctx.TempDir, "libomp.dll")));
    }

    // clang-cl takes include folders and options from the environment, so a change between builds must recompile
    // mutant: ClangClToolchain.GetCompilerIdentity without one of the names
    [SkippableTheory]
    [InlineData("CL", "/DFOO=1")]
    [InlineData("_CL_", "/DFOO=1")]
    [InlineData("INCLUDE", @"X:\__dummy__\include")]
    [InlineData("EXTERNAL_INCLUDE", @"X:\__dummy__\include")]
    [InlineData("CPATH", @"X:\__dummy__\include")]
    [InlineData("CPLUS_INCLUDE_PATH", @"X:\__dummy__\include")]
    [InlineData("CCC_OVERRIDE_OPTIONS", "+-DFOO=1")]
    [Scenario(TestScenario.Boundary)]
    public void CompileCppToNativeTask_ClangClEnvironmentChanged_Recompiles(string name, string value)
    {
        Skip.If(RuntimeInformation.ProcessArchitecture == Architecture.Arm64, "The task builds x64 only with clang-cl.");
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var llvm = ctx.CreateFakeLlvm();
        var objDir = Path.Combine(ctx.TempDir, "objs");
        int CountCompiles() => ClangClCalls(ctx).Count(c => c.Arguments.Contains("/c ", StringComparison.Ordinal));
        bool Build() => ctx.CreateCppTask(
            ["kernel.cpp"], ctx.CreateClangClToolchain(NativeInstructionSet.X8664, llvm), objDir).Execute();

        Assert.True(Build());
        Assert.True(Build());
        Assert.Equal(1, CountCompiles());

        // The compiler runs in the environment that vcvarsall.bat printed; the later line of a name wins, and every other
        // variable keeps its value, so only the one under test differs
        ctx.Runner.CmdStandardOutput += $"\r\n{name}={value}";
        Assert.True(Build());
        Assert.Equal(2, CountCompiles());
    }

    [Fact]
    public void CompileCppToNativeTask_MsvcToolchain_HasNoRuntimeLibraries()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateMsvcToolchain());

        Assert.True(task.Execute());

        Assert.Empty(task.OutputRuntimeLibraries);
        Assert.False(File.Exists(Path.Combine(ctx.TempDir, "libomp.dll")));
    }

    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.SadPath)]
    public void CompileCppToNativeTask_MsvcWithLevelV3_LogsErrorAndFails()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Linux does not read CuriusNativeInstructionSet.");
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateMsvcToolchain());
        task.CuriusNativeInstructionSet = "x86-64-v3";

        Assert.False(task.Execute());

        Assert.Contains(
            "CuriusNativeInstructionSet 'x86-64-v3' needs CuriusNativeCompiler=ClangCl; MSVC builds the native module for x86-64.",
            ctx.BuildEngine.LoggedErrors);
    }

    [Theory]
    [InlineData("Gcc", "", "CuriusNativeCompiler value 'Gcc' is invalid. Supported values are 'Msvc' and 'ClangCl'.")]
    [InlineData("", "v2", "CuriusNativeInstructionSet value 'v2' is invalid. Supported values are 'x86-64', 'x86-64-v3' and 'x86-64-v4'.")]
    [Scenario(TestScenario.SadPath)]
    public void CompileCppToNativeTask_InvalidNativeCompilerOrInstructionSet_LogsErrorAndFails(
        string compiler,
        string instructionSet,
        string expected)
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateGccClangToolchain("g++"));
        task.CuriusNativeCompiler = compiler;
        task.CuriusNativeInstructionSet = instructionSet;

        Assert.False(task.Execute());

        Assert.Equal(expected, Assert.Single(ctx.BuildEngine.LoggedErrors));
    }

    [SkippableTheory]
    [Platform(TestPlatform.Windows)]
    [InlineData("", typeof(MsvcToolchain))]
    [InlineData("msvc", typeof(MsvcToolchain))]
    [InlineData("ClangCl", typeof(ClangClToolchain))]
    [InlineData(" clangcl ", typeof(ClangClToolchain))]
    public void CompileCppToNativeTask_CompilerProperty_SelectsToolchain(string value, Type expected)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "The property selects a toolchain on Windows only.");
        Skip.If(RuntimeInformation.ProcessArchitecture == Architecture.Arm64, "clang-cl builds x64 only.");
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = new CompileCppToNativeTask
        {
            BuildEngine = ctx.BuildEngine,
            CppSources = [new TaskItem(Path.Combine(ctx.TempDir, "kernel.cpp"))],
            OutputDirectory = ctx.TempDir,
            ProcessRunner = ctx.Runner,
            DisableVcvarsCache = true,
            CuriusNativeCompiler = value,
            CuriusClangClPath = ctx.CreateFakeLlvm()
        };

        // The fake vswhere is not wired into the task, so the run itself may skip or fail; the toolchain it chose is
        // what is asserted
        _ = task.Execute();

        Assert.IsType(expected, task.Toolchain);
    }

    [SkippableFact]
    public void CompileCppToNativeTask_ClangClOnLinux_WarnsCURI5009()
    {
        Skip.If(OperatingSystem.IsWindows(), "Windows builds with clang-cl.");
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = new CompileCppToNativeTask
        {
            BuildEngine = ctx.BuildEngine,
            CppSources = [new TaskItem(Path.Combine(ctx.TempDir, "kernel.cpp"))],
            OutputDirectory = ctx.TempDir,
            ProcessRunner = ctx.Runner,
            DisableVcvarsCache = true,
            CuriusNativeCompiler = "ClangCl"
        };

        _ = task.Execute();

        Assert.Single(ctx.BuildEngine.LoggedWarningCodes, c => c == "CURI5009");
        Assert.IsType<GccClangToolchain>(task.Toolchain);
    }

    [SkippableFact]
    public void CompileCppToNativeTask_ClangClOnLinuxWithSanitizers_BuildsWithGccAndWarnsOnly()
    {
        Skip.If(OperatingSystem.IsWindows(), "Windows builds with clang-cl.");
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        var task = new CompileCppToNativeTask
        {
            BuildEngine = ctx.BuildEngine,
            CppSources = [new TaskItem(Path.Combine(ctx.TempDir, "kernel.cpp"))],
            OutputDirectory = ctx.TempDir,
            ProcessRunner = ctx.Runner,
            DisableVcvarsCache = true,
            CuriusNativeCompiler = "ClangCl",
            CuriusNativeInstructionSet = "x86-64-v4",
            CuriusNativeSanitizers = "address"
        };

        _ = task.Execute();

        // Linux does not read the compiler properties: no error of the ClangCl combination table
        Assert.DoesNotContain(ctx.BuildEngine.LoggedErrors, e => e.Contains("ClangCl", StringComparison.Ordinal));
    }

    [Fact]
    public void ClangClToolchain_CompilerIdentity_CarriesVersionOfClangCl()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.Runner.VersionCheckOutput = "clang version 23.1.7 (https://example.invalid)\nTarget: x86_64-pc-windows-msvc";
        var toolchain = ctx.CreateClangClToolchain();
        Assert.Equal(ToolchainPreparationResult.Ready, toolchain.PrepareEnvironment(["x64"], CreateLog(ctx)));

        var identity = toolchain.GetCompilerIdentity("x64");

        Assert.EndsWith("clang-cl.exe", identity.Path, StringComparison.Ordinal);
        Assert.Equal("clang version 23.1.7 (https://example.invalid)", identity.Version);
        Assert.Contains("CCC_OVERRIDE_OPTIONS=", identity.Environment, StringComparison.Ordinal);
    }
}
