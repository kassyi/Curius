#nullable enable
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kassyi.Curius.Compiler.Tasks;
using Kassyi.Curius.Compiler.Tasks.Toolchains;
using Microsoft.Build.Utilities;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Tasks;

/// <summary>
/// The freestanding build mode and the missing-compiler warning of the native toolchains, checked with a fake
/// process runner (any OS): the flags that leave out the C runtime, the linker, the absence of a Visual Studio
/// environment, and which failures stay errors.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Compiler)]
public class FreestandingNativeBuildTests
{
    private const string TargetFlags = "--no-default-config --target=x86_64-pc-windows-msvc -m64";

    static FreestandingNativeBuildTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    // The architecture the task builds for when it is not asked for both
    private static string HostArchitecture =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    private static TaskLoggingHelper CreateLog(CompileTaskTestContext ctx) => new(ctx.BuildEngine, "test");

    private static ClangClToolchain CreateFreestanding(
        CompileTaskTestContext ctx,
        string? clangClPath = null,
        bool missingCompilerIsWarning = false,
        NativeInstructionSet set = NativeInstructionSet.X8664) =>
        new(ctx.Runner, set, clangClPath ?? ctx.CreateFakeLlvm(withRuntime: false, withImportLibrary: false),
            disableCache: true, ctx.FakeVswherePath, freestanding: true,
            missingCompilerIsWarning: missingCompilerIsWarning);

    private static bool IsToolCall(ProcessStartInfo info, string tool) =>
        info.FileName.EndsWith(tool, StringComparison.OrdinalIgnoreCase) &&
        !info.Arguments.Contains("--version", StringComparison.Ordinal);

    // Compiles one source and links its object with the toolchain directly (the task picks the host architecture,
    // which is not x64 on every machine that runs these tests)
    private static bool CompileAndLink(CompileTaskTestContext ctx, ClangClToolchain toolchain)
    {
        var log = CreateLog(ctx);
        Assert.Equal(ToolchainPreparationResult.Ready, toolchain.PrepareEnvironment(["x64"], log));
        var source = ctx.CreateDummySource("kernel.cpp", "// source");
        var obj = Path.Combine(ctx.TempDir, "objs", "kernel.obj");
        return toolchain.TryCompileToObject(source, obj, "x64", runsOnNativeStacks: false, log) &&
               toolchain.TryLinkSharedLibrary(
                   [obj], Path.Combine(ctx.TempDir, "mod_x64.dll"), "x64", runsOnNativeStacks: false, log);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ClangClToolchain_FreestandingCompileArguments_LeaveOutTheRuntime()
    {
        using var ctx = new CompileTaskTestContext();

        var args = CreateFreestanding(ctx).BuildCompileObjectArguments(
            "a.cpp", "a.obj", "x64", runsOnNativeStacks: false);

        Assert.StartsWith(TargetFlags + " /c ", args, StringComparison.Ordinal);
        foreach (var flag in new[]
                 {
                     "/clang:-ffreestanding", "/GS-", "/Zl", "/clang:-mno-stack-arg-probe", "/O2",
                     "/clang:-fno-finite-loops"
                 })
        {
            Assert.Contains(flag, args, StringComparison.Ordinal);
        }

        // The compile of a module with a runtime asks for OpenMP and exception handling; here neither exists
        Assert.DoesNotContain("/openmp", args, StringComparison.Ordinal);
        Assert.DoesNotContain("/EHs", args, StringComparison.Ordinal);
        Assert.DoesNotContain("-march", args, StringComparison.Ordinal);
        Assert.EndsWith(" \"a.cpp\" /Fo:\"a.obj\"", args, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ClangClToolchain_FreestandingBuild_StartsNoVisualStudioEnvironment()
    {
        using var ctx = new CompileTaskTestContext();
        // A start info sees the process environment, which a Visual Studio developer shell gives an INCLUDE of its own
        ctx.SetEnv("INCLUDE", null);

        Assert.True(CompileAndLink(ctx, CreateFreestanding(ctx)), string.Join("\n", ctx.BuildEngine.LoggedErrors));

        // vcvarsall.bat alone costs more than two seconds; the compile and the link need none of it
        Assert.DoesNotContain(ctx.Runner.Invocations,
            i => i.FileName.EndsWith("vswhere.exe", StringComparison.OrdinalIgnoreCase) ||
                 i.FileName.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase));
        var compile = Assert.Single(ctx.Runner.Invocations, i => IsToolCall(i, "clang-cl.exe"));
        Assert.Contains("/clang:-ffreestanding", compile.Arguments, StringComparison.Ordinal);
        var link = Assert.Single(ctx.Runner.Invocations, i => IsToolCall(i, "lld-link.exe"));
        Assert.Contains("/DLL /NOENTRY /NODEFAULTLIB /MACHINE:X64", link.Arguments, StringComparison.Ordinal);
        Assert.Contains("/OUT:\"" + Path.Combine(ctx.TempDir, "mod_x64.dll") + "\"", link.Arguments,
            StringComparison.Ordinal);
        Assert.DoesNotContain("-fuse-ld", link.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("/ENTRY", link.Arguments, StringComparison.Ordinal);
        // Both tools start with no environment of their own: the process environment is what they see
        Assert.All(ctx.Runner.Invocations, i => Assert.DoesNotContain("INCLUDE", i.Environment.Keys.Cast<string>()));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_FreestandingBuildWithoutLldLink_NamesTheMissingLinker()
    {
        using var ctx = new CompileTaskTestContext();
        var path = ctx.CreateFakeLlvm(withRuntime: false, withImportLibrary: false, withLldLink: false);
        var toolchain = CreateFreestanding(ctx, path);

        var result = toolchain.PrepareEnvironment(["x64"], CreateLog(ctx));

        Assert.Equal(ToolchainPreparationResult.Failed, result);
        Assert.Contains("CURI5007", ctx.BuildEngine.LoggedErrorCodes);
        Assert.Contains("no lld-link.exe beside it", Assert.Single(ctx.BuildEngine.LoggedErrors),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_NoLlvm_IsAWarningOnlyWhenTheCompilerMayBeMissing(bool freestanding, bool mayBeMissing)
    {
        using var ctx = new CompileTaskTestContext();
        var missing = Path.Combine(ctx.TempDir, "nowhere", "clang-cl.exe");
        var toolchain = new ClangClToolchain(
            ctx.Runner, NativeInstructionSet.X8664, missing, disableCache: true, ctx.FakeVswherePath,
            freestanding: freestanding, missingCompilerIsWarning: mayBeMissing);

        var result = toolchain.PrepareEnvironment(["x64"], CreateLog(ctx));

        if (mayBeMissing)
        {
            Assert.Equal(ToolchainPreparationResult.SkipCompilation, result);
            Assert.Empty(ctx.BuildEngine.LoggedErrors);
            Assert.Equal(["CURI5010"], ctx.BuildEngine.LoggedWarningCodes);
            Assert.Contains($"Probed: {missing} (not found)", Assert.Single(ctx.BuildEngine.LoggedWarnings),
                StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(ToolchainPreparationResult.Failed, result);
            Assert.Equal(["CURI5007"], ctx.BuildEngine.LoggedErrorCodes);
            Assert.Empty(ctx.BuildEngine.LoggedWarnings);
        }
    }

    [Theory]
    [InlineData("compile")]
    [InlineData("link")]
    [Scenario(TestScenario.SadPath)]
    public void ClangClToolchain_FreestandingToolFails_StaysAnErrorWhenTheCompilerMayBeMissing(string step)
    {
        using var ctx = new CompileTaskTestContext();
        ctx.Runner.OnRun = (info, _) =>
        {
            var isCompile = IsToolCall(info, "clang-cl.exe");
            var isLink = IsToolCall(info, "lld-link.exe");
            if ((step == "compile" && isCompile) || (step == "link" && isLink))
            {
                ctx.Runner.NextExitCode = 1;
                ctx.Runner.NextStandardError = "error: broken";
            }
        };

        var succeeded = CompileAndLink(ctx, CreateFreestanding(ctx, missingCompilerIsWarning: true));

        Assert.False(succeeded);
        Assert.Empty(ctx.BuildEngine.LoggedWarningCodes.Where(code => code == "CURI5010"));
        var tool = step == "compile" ? "clang-cl" : "lld-link";
        Assert.Contains($"{tool} {step} failed with exit code 1.", ctx.BuildEngine.LoggedErrors);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GccClangToolchain_FreestandingArguments_LeaveOutTheRuntime()
    {
        using var ctx = new CompileTaskTestContext();
        var toolchain = new GccClangToolchain(ctx.Runner, "g++", hostArchitecture: "x64", freestanding: true);
        var log = CreateLog(ctx);
        Assert.Equal(ToolchainPreparationResult.Ready, toolchain.PrepareEnvironment(["x64"], log));
        var source = ctx.CreateDummySource("kernel.cpp", "// source");

        Assert.True(toolchain.TryCompileToObject(
            source, Path.Combine(ctx.TempDir, "k.o"), "x64", runsOnNativeStacks: false, log));
        Assert.True(toolchain.TryLinkSharedLibrary([Path.Combine(ctx.TempDir, "k.o")],
            Path.Combine(ctx.TempDir, "mod_x64.dll"), "x64", runsOnNativeStacks: false, log));

        var compile = Assert.Single(
            ctx.Runner.Invocations, i => i.Arguments.StartsWith("-c ", StringComparison.Ordinal));
        foreach (var flag in new[] { "-ffreestanding", "-fno-stack-protector", "-fno-exceptions", "-fPIC", "-O2" })
        {
            Assert.Contains(flag, compile.Arguments, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("-fopenmp", compile.Arguments, StringComparison.Ordinal);
        var link = Assert.Single(
            ctx.Runner.Invocations, i => i.Arguments.Contains("-shared", StringComparison.Ordinal));
        Assert.StartsWith(
            "-shared -ffreestanding -nostdlib -fPIC -Wl,--no-undefined ", link.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("-fopenmp", link.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GccClangToolchain_DefaultArguments_StillLinkTheOpenMpRuntime()
    {
        using var ctx = new CompileTaskTestContext();
        var toolchain = ctx.CreateGccClangToolchain();
        var log = CreateLog(ctx);
        Assert.Equal(ToolchainPreparationResult.Ready, toolchain.PrepareEnvironment([HostArchitecture], log));
        var source = ctx.CreateDummySource("kernel.cpp", "// source");

        Assert.True(toolchain.TryCompileToObject(
            source, Path.Combine(ctx.TempDir, "k.o"), HostArchitecture, runsOnNativeStacks: false, log));

        var compile = Assert.Single(
            ctx.Runner.Invocations, i => i.Arguments.StartsWith("-c ", StringComparison.Ordinal));
        Assert.Contains("-fopenmp", compile.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("-ffreestanding", compile.Arguments, StringComparison.Ordinal);
    }
}

/// <summary>
/// The task properties <c>Freestanding</c> and <c>MissingCompilerIsWarning</c>, with the toolchain the task creates
/// itself (clang-cl on Windows), as MSBuild runs it.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Platform(TestPlatform.Windows)]
public class FreestandingNativeTaskTests
{
    static FreestandingNativeTaskTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    private static CompileCppToNativeTask CreateTask(CompileTaskTestContext ctx, string? clangClPath = null)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "The task picks clang-cl on Windows only.");
        Skip.If(
            RuntimeInformation.ProcessArchitecture == Architecture.Arm64,
            "The task builds x64 only with clang-cl.");
        ctx.CreateDummySource("HostProducts.cpp", "// source");
        var task = ctx.CreateCppTaskWithDefaultToolchain(["HostProducts.cpp"]);
        task.CuriusNativeCompiler = "ClangCl";
        task.CuriusNativeInstructionSet = "x86-64";
        task.CuriusClangClPath = clangClPath ?? ctx.CreateFakeLlvm(withRuntime: false, withImportLibrary: false);
        task.Freestanding = true;
        return task;
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Execute_Freestanding_CompilesAndLinksWithoutAVisualStudioEnvironment()
    {
        using var ctx = new CompileTaskTestContext();
        var task = CreateTask(ctx);

        Assert.True(task.Execute(), string.Join("\n", ctx.BuildEngine.LoggedErrors));

        var library = Assert.Single(task.OutputDlls);
        Assert.Equal(Path.Combine(ctx.TempDir, "HostProducts_x64.dll"), library.ItemSpec);
        Assert.Empty(task.OutputRuntimeLibraries);
        Assert.DoesNotContain(ctx.Runner.Invocations,
            i => i.FileName.EndsWith("vswhere.exe", StringComparison.OrdinalIgnoreCase) ||
                 i.FileName.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ctx.Runner.Invocations,
            i => i.FileName.EndsWith("lld-link.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ctx.Runner.Invocations,
            i => i.Arguments.Contains("/clang:-ffreestanding", StringComparison.Ordinal));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Execute_FreestandingSecondRun_SkipsTheUnchangedCompile()
    {
        using var ctx = new CompileTaskTestContext();
        Assert.True(CreateTask(ctx).Execute(), string.Join("\n", ctx.BuildEngine.LoggedErrors));
        var compiles = ctx.Runner.Invocations
            .Count(i => i.Arguments.Contains("/clang:-ffreestanding", StringComparison.Ordinal));

        // The command record keys the object on the compiler identity, which must be read with no Visual Studio
        // environment too
        Assert.True(CreateTask(ctx).Execute(), string.Join("\n", ctx.BuildEngine.LoggedErrors));

        Assert.Equal(1, compiles);
        Assert.Equal(
            compiles,
            ctx.Runner.Invocations.Count(i => i.Arguments.Contains("/clang:-ffreestanding", StringComparison.Ordinal)));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Execute_FreestandingWithoutClangCl_WarnsAndBuildsNothingWhenAllowed()
    {
        using var ctx = new CompileTaskTestContext();
        var task = CreateTask(ctx, Path.Combine(ctx.TempDir, "nowhere", "clang-cl.exe"));
        task.MissingCompilerIsWarning = true;

        Assert.True(task.Execute());

        Assert.Equal(["CURI5010"], ctx.BuildEngine.LoggedWarningCodes);
        Assert.Empty(ctx.BuildEngine.LoggedErrors);
        Assert.Empty(task.OutputDlls);
        Assert.Empty(ctx.Runner.Invocations);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Execute_FreestandingWithoutClangCl_FailsByDefault()
    {
        using var ctx = new CompileTaskTestContext();
        var task = CreateTask(ctx, Path.Combine(ctx.TempDir, "nowhere", "clang-cl.exe"));

        Assert.False(task.Execute());

        Assert.Contains("CURI5007", ctx.BuildEngine.LoggedErrorCodes);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Execute_FreestandingCompileFails_StaysAnErrorWhenAllowedToMissTheCompiler()
    {
        using var ctx = new CompileTaskTestContext();
        var task = CreateTask(ctx);
        task.MissingCompilerIsWarning = true;
        ctx.Runner.NextExitCode = 1;
        ctx.Runner.NextStandardError = "error: broken";

        Assert.False(task.Execute());

        Assert.Empty(ctx.BuildEngine.LoggedWarningCodes.Where(code => code == "CURI5010"));
        Assert.Contains("clang-cl compile failed with exit code 1.", ctx.BuildEngine.LoggedErrors);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Execute_FreestandingWithMsvc_FailsWithTheNeededSetting()
    {
        using var ctx = new CompileTaskTestContext();
        var task = CreateTask(ctx);
        task.CuriusNativeCompiler = "Msvc";

        Assert.False(task.Execute());

        Assert.Contains(
            ctx.BuildEngine.LoggedErrors,
            e => e.Contains("CuriusNativeCompiler=ClangCl", StringComparison.Ordinal));
        Assert.Empty(ctx.Runner.Invocations);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Execute_FreestandingAtAHigherInstructionSet_Fails()
    {
        using var ctx = new CompileTaskTestContext();
        var task = CreateTask(ctx);
        task.CuriusNativeInstructionSet = string.Empty;

        // An empty value means x86-64-v3 for clang-cl, and a module with no CPU guard must run on every x86-64 CPU
        Assert.False(task.Execute());

        Assert.Contains(ctx.BuildEngine.LoggedErrors, e => e.Contains("x86-64", StringComparison.Ordinal));
        Assert.Empty(ctx.Runner.Invocations);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Execute_FreestandingWithSanitizers_Fails()
    {
        using var ctx = new CompileTaskTestContext();
        var task = CreateTask(ctx);
        task.CuriusNativeSanitizers = "address";

        Assert.False(task.Execute());

        Assert.Contains(ctx.BuildEngine.LoggedErrors, e => e.Contains("Freestanding", StringComparison.Ordinal));
    }
}
