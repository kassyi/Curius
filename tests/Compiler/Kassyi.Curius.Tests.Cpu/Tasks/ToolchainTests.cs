#nullable enable
using Kassyi.Curius.Compiler.Tasks;
using Kassyi.Curius.Compiler.Tasks.Toolchains;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Tasks;

[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Compiler)]
[Scenario(TestScenario.SadPath)]
public class ToolchainTests
{
    static ToolchainTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    [Fact]
    public void MsvcToolchain_ExitCodeZeroWithC4068_LogsMsBuildWarning()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        ctx.Runner.NextStandardOutput = @"X:\__dummy__\kernel.cpp(42): warning C4068: unknown pragma 'unroll'";

        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateMsvcToolchain());
        Assert.True(task.Execute());
        Assert.Contains(ctx.BuildEngine.LoggedWarnings, w => w.Contains("unknown pragma 'unroll'"));
    }

    [Fact]
    public void GccClangToolchain_ExitCodeZeroWithWarning_LogsMsBuildWarning()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cpp", "// source");
        ctx.Runner.NextStandardError = "kernel.cpp:42:5: warning: label 'unused' defined but not used [-Wunused-label]";

        var task = ctx.CreateCppTask(["kernel.cpp"], ctx.CreateGccClangToolchain("g++"));
        Assert.True(task.Execute());
        Assert.Contains(ctx.BuildEngine.LoggedWarnings, w => w.Contains("-Wunused-label"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void MsvcToolchain_CommandLines_AreUnchangedByTheClangClSupport()
    {
        using var ctx = new CompileTaskTestContext();
        var toolchain = ctx.CreateMsvcToolchain();
        var log = new Microsoft.Build.Utilities.TaskLoggingHelper(ctx.BuildEngine, "test");
        Assert.Equal(ToolchainPreparationResult.Ready, toolchain.PrepareEnvironment(["x64"], log));

        // The exact strings of the build before CuriusNativeCompiler existed: the incremental command records of
        // existing object files stay valid
        Assert.Equal(
            "/Oi /Ot /Oy /Ob2 /GF /Gy /c /nologo /std:c++17 /openmp /EHs /Zc:preprocessor /bigobj /we4533 \"a.cpp\" /Fo:\"a.obj\"",
            toolchain.BuildCompileObjectArguments("a.cpp", "a.obj", "x64", runsOnNativeStacks: false));
        Assert.True(toolchain.TryLinkSharedLibrary(
            [Path.Combine(ctx.TempDir, "a.obj")], Path.Combine(ctx.TempDir, "m.dll"), "x64", runsOnNativeStacks: false, log));
        var link = ctx.Runner.Invocations.Last(static i => i.Arguments.Contains("/LD", StringComparison.Ordinal));
        Assert.Equal(
            $"/nologo /LD /openmp \"{Path.Combine(ctx.TempDir, "a.obj")}\" /Fe:\"{Path.Combine(ctx.TempDir, "m.dll")}\"",
            link.Arguments);
        Assert.Empty(toolchain.RuntimeLibraries);
    }

    [Fact]
    public void ClangClToolchain_WarningWithParenLocation_LogsFileLineAndFlag()
    {
        using var ctx = new CompileTaskTestContext();
        var source = ctx.CreateDummySource("kernel.cpp", "// source");
        ctx.Runner.NextStandardOutput =
            @"X:\__dummy__\kernel.cpp(42,7): warning: braces around scalar initializer [-Wbraced-scalar-init]";
        var toolchain = ctx.CreateClangClToolchain();
        var log = new Microsoft.Build.Utilities.TaskLoggingHelper(ctx.BuildEngine, "test");
        Assert.Equal(ToolchainPreparationResult.Ready, toolchain.PrepareEnvironment(["x64"], log));

        Assert.True(toolchain.TryCompileToObject(
            source, Path.Combine(ctx.TempDir, "kernel.obj"), "x64", runsOnNativeStacks: false, log));

        Assert.Equal([(@"X:\__dummy__\kernel.cpp", 42, 7)], ctx.BuildEngine.LoggedWarningLocations);
        Assert.Equal(["-Wbraced-scalar-init"], ctx.BuildEngine.LoggedWarningCodes);
    }
}
