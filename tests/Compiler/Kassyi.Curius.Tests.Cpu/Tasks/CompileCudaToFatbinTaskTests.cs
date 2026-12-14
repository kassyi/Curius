#nullable enable
using Kassyi.Curius.Compiler.Tasks;
using Kassyi.Curius.Compiler.Tasks.Helpers;
using System.Diagnostics;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Tasks;

[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Compiler)]
public class CompileCudaToFatbinTaskTests
{
    static CompileCudaToFatbinTaskTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    [Fact]
    public void CompileCudaToFatbinTask_WhenNoCudaEnv_SkipsAndSucceeds()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.SetEnv("CURIUS_TEST_NO_CUDA", "1");
        var task = ctx.CreateCudaTask(["dummy.cu"]);
        task.TargetArchitectures = "sm_86";
        Assert.True(task.Execute());
        Assert.Empty(task.OutputFatbins);
    }

    [Fact]
    public void CompileCudaToFatbinTask_WhenNvccMissing_SkipsGracefully()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.SetEnv("CURIUS_TEST_NO_CUDA", null);
        var task = ctx.CreateCudaTask(["dummy.cu"], null);
        task.ProcessRunner = new ProcessRunner();
        task.NvccPath = "non_existent_nvcc_executable_12345";
        task.TargetArchitectures = "sm_86";
        Assert.True(task.Execute());
        Assert.Empty(task.OutputFatbins);
        Assert.Contains(ctx.BuildEngine.LoggedWarnings, w => w.Contains("CUDA compiler (nvcc) was not found"));
    }

    [Fact]
    public void CompileCudaToFatbinTask_CombinedFatbinName_Specified_ShouldBundleSources()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel1.cu", "// cuda source 1");
        ctx.CreateDummySource("kernel2.cu", "// cuda source 2");

        var task = ctx.CreateCudaTask(["kernel1.cu", "kernel2.cu"], "native_benchmarks.fatbin");
        task.MockCompilation = true;

        Assert.True(task.Execute());
        var outputItem = Assert.Single(task.OutputFatbins);
        var expectedPath = Path.Combine(ctx.TempDir, "native_benchmarks.cfatbin");
        Assert.Equal(expectedPath, outputItem.ItemSpec);
        Assert.True(File.Exists(expectedPath));
        Assert.Equal("Kassyi.Curius.Kernels.native_benchmarks.cfatbin", outputItem.GetMetadata("LogicalName"));
    }

    [Theory]
    [InlineData(new[] { "kernel1.cu", "kernel2.cu" }, "sm_86", "combined_fatbin")]
    [InlineData(new[] { "kernel.cu" }, "compute_86,sm_86;compute_89,sm_89", "combined_fatbin")]
    [InlineData(new[] { "combined_fatbin_bundle.cu", "kernel2.cu" }, "sm_86", "combined_fatbin")]
    public void CompileCudaToFatbinTask_CombinedFatbinName_SuccessCases(string[] sources, string targetArch,
        string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        foreach (var s in sources) ctx.CreateDummySource(s);
        ctx.Runner.NextStandardOutput = "Success combined";

        var task = ctx.CreateCudaTask(sources, combinedName);
        task.TargetArchitectures = targetArch;

        Assert.True(task.Execute());
        var output = Assert.Single(task.OutputFatbins);
        Assert.Contains($"{combinedName}.cfatbin", output.ItemSpec);
    }

    [Theory]
    [InlineData("combined_fatbin", true)] // Combined, UpToDate
    [InlineData("combined_fatbin", false)] // Combined, NotUpToDate
    [InlineData("", true)] // Individual, UpToDate
    [InlineData("", false)] // Individual, NotUpToDate
    public void CompileCudaToFatbinTask_TimestampCheck(string? combinedName, bool isUpToDate)
    {
        using var ctx = new CompileTaskTestContext();
        var src = ctx.CreateDummySource("kernel1.cu", "dummy1");
        var outFileName = string.IsNullOrEmpty(combinedName) ? "kernel1.cfatbin" : $"{combinedName}.cfatbin";
        var outPath = Path.Combine(ctx.TempDir, outFileName);

        // A first build writes the fatbin and the nvcc command record, so that only the timestamps differ below
        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], combinedName).Execute());
        Assert.True(File.Exists(outPath + ".nvcc"));
        ctx.Runner.Invocations.Clear();

        // If up to date: dest is newer than src. If not: src is newer than dest.
        var destOffset = isUpToDate ? 10 : -10;
        var srcOffset = isUpToDate ? -10 : 10;
        File.SetLastWriteTimeUtc(outPath, DateTime.UtcNow.AddSeconds(destOffset));
        File.SetLastWriteTimeUtc(src, DateTime.UtcNow.AddSeconds(srcOffset));

        var task = ctx.CreateCudaTask(["kernel1.cu"], combinedName);

        Assert.True(task.Execute());
        Assert.Single(task.OutputFatbins);

        if (isUpToDate)
        {
            Assert.DoesNotContain(ctx.Runner.Invocations, i => i.Arguments.Contains("--fatbin"));
        }
        else
        {
            Assert.Contains(ctx.Runner.Invocations, i => i.Arguments.Contains("--fatbin"));
        }
    }

    [Fact]
    public void CompileCudaToFatbinTask_OnBeforeExecute_Fails()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.Runner.OverrideVswhere = true;
        var task = ctx.CreateCudaTask(["dummy.cu"]);
        Assert.False(task.Execute());
    }

    // ptxas lines of nvcc 13.4 for two overloads of a recursive device function
    private const string SpilledInFibO0 =
        "ptxas warning : Registers are spilled to local memory in function " +
        "'_Z39__curius_fn_SpillProbe__Kernels__Fib_o0i', 12 bytes spill stores, 12 bytes spill loads\n" +
        "ptxas info    : Function properties for _Z39__curius_fn_SpillProbe__Kernels__Fib_o0i\n" +
        "    16 bytes stack frame, 12 bytes spill stores, 12 bytes spill loads\n";

    private const string SpilledInFibO1 =
        "ptxas warning : Registers are spilled to local memory in function " +
        "'_Z39__curius_fn_SpillProbe__Kernels__Fib_o1x', 12 bytes spill stores, 12 bytes spill loads\n" +
        "ptxas info    : Function properties for _Z39__curius_fn_SpillProbe__Kernels__Fib_o1x\n" +
        "    16 bytes stack frame, 12 bytes spill stores, 12 bytes spill loads\n";

    private const string FibO0Line = "// curius:suppress CURI5001 __curius_fn_SpillProbe__Kernels__Fib_o0\n";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CompileCudaToFatbinTask_SuppressionLineNamesTheFunction_LogsNoCuri5001()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel1.cu", FibO0Line + "int __curius_fn_SpillProbe__Kernels__Fib_o0(int x);\n");
        ctx.Runner.NextStandardError = SpilledInFibO0;

        var task = ctx.CreateCudaTask(["kernel1.cu"], null);

        Assert.True(task.Execute());
        Assert.DoesNotContain("CURI5001", ctx.BuildEngine.LoggedWarningCodes);
    }

    // Another overload of the listed function (a kernel without the pragma reaching it is the same case)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CompileCudaToFatbinTask_SpillOfAFunctionNotOnTheLine_LogsCuri5001()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel1.cu", FibO0Line + "int __curius_fn_SpillProbe__Kernels__Fib_o0(int x);\n");
        ctx.Runner.NextStandardError = SpilledInFibO0 + SpilledInFibO1;

        var task = ctx.CreateCudaTask(["kernel1.cu"], null);

        Assert.True(task.Execute());
        Assert.Single(ctx.BuildEngine.LoggedWarningCodes, static code => code == "CURI5001");
    }

    // The marker without names, as the generator wrote it before it listed names, silences nothing
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CompileCudaToFatbinTask_MarkerWithoutNames_LogsCuri5001()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel1.cu", "// curius:suppress CURI5001\ndummy");
        ctx.Runner.NextStandardError =
            "ptxas warning : Registers are spilled to local memory in function '_Z3fooi', 8 bytes spill stores, " +
            "8 bytes spill loads\nptxas info    : Function properties for _Z3fooi\n";

        var task = ctx.CreateCudaTask(["kernel1.cu"], null);

        Assert.True(task.Execute());
        Assert.Single(ctx.BuildEngine.LoggedWarningCodes, static code => code == "CURI5001");
    }

    [Fact]
    public void CompileCudaToFatbinTask_CombinedFatbinName_CreateOutputDirectory()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cu");

        var outDir = Path.Combine(ctx.TempDir, "OutDir"); // Does not exist
        var task = ctx.CreateCudaTask(["kernel.cu"]);
        task.OutputDirectory = outDir;
        task.MockCompilation = true;

        Assert.True(task.Execute());
        Assert.True(Directory.Exists(outDir));
        Assert.Single(task.OutputFatbins);
    }

    [Fact]
    public void CompileCudaToFatbinTask_CombinedFatbinName_BundleFile_WriteFailure()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cu");

        // A directory with the exact name of the bundle file makes File.WriteAllText throw
        // an IOException / UnauthorizedAccessException
        Directory.CreateDirectory(Path.Combine(ctx.TempDir, "combined_fatbin_bundle.cu"));

        var task = ctx.CreateCudaTask(["kernel.cu"]);
        Assert.False(task.Execute());
        Assert.Contains(ctx.BuildEngine.LoggedErrors, e => e.Contains("Failed to write bundle file"));
    }

    [Theory]
    [InlineData("combined_fatbin")]
    [InlineData(null)]
    public void CompileCudaToFatbinTask_OutputMissing_LogsError(string? combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cu");
        ctx.Runner.SimulateCompilationOutput = false;

        var task = ctx.CreateCudaTask(["kernel.cu"], combinedName);
        Assert.False(task.Execute());
        Assert.Contains(ctx.BuildEngine.LoggedErrors,
            e => e.Contains("nvcc succeeded but output fatbin was not found"));
    }

    [Fact]
    public void CompileCudaToFatbinTask_CombinedFatbinName_MissingSourceFile_NotUpToDate()
    {
        using var ctx = new CompileTaskTestContext();
        // File is missing, but output exists (with the nvcc command record of a first build)
        File.WriteAllText(Path.Combine(ctx.TempDir, "combined_fatbin.cfatbin"), "old content");
        Assert.True(ctx.CreateCudaTask(["missing.cu"]).Execute());
        ctx.Runner.Invocations.Clear();

        var task = ctx.CreateCudaTask(["missing.cu"]);
        Assert.True(task.Execute());
        Assert.Single(task.OutputFatbins);
        Assert.DoesNotContain(ctx.Runner.Invocations, i => i.Arguments.Contains("--fatbin"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CompileCudaToFatbinTask_GccClangToolchain_SkipsVcvarsAndMsvcFlags()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cu", "// cuda source");
        ctx.Runner.OverrideVswhere = true; // Even if vswhere fails, Linux toolchain must not call it

        var toolchain = ctx.CreateGccClangToolchain("g++");
        var task = ctx.CreateCudaTask(["kernel.cu"], combinedName: null, toolchain: toolchain);
        task.TargetArchitectures = "compute_86,sm_86";

        Assert.True(task.Execute());
        Assert.Single(task.OutputFatbins);
        Assert.DoesNotContain(ctx.Runner.Invocations,
            i => i.FileName.EndsWith("vswhere.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ctx.Runner.Invocations,
            i => IsNvccFatbinRun(i) && !i.Arguments.Contains("/wd4819"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CompileCudaToFatbinTask_MsvcToolchain_PassesConformingPreprocessor()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("kernel.cu", "// cuda source");

        var task = ctx.CreateCudaTask(["kernel.cu"], combinedName: null, toolchain: ctx.CreateMsvcToolchain());
        task.TargetArchitectures = "compute_86,sm_86";

        Assert.True(task.Execute());
        Assert.Contains(ctx.Runner.Invocations,
            i => i.FileName.Contains("nvcc") &&
                 i.Arguments.Contains("/Zc:preprocessor") &&
                 !i.Arguments.Contains("CCCL_IGNORE_MSVC_TRADITIONAL_PREPROCESSOR_WARNING"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("combined_fatbin")]
    [Scenario(TestScenario.HappyPath)]
    public void CompileCudaToFatbinTask_SameCommand_SecondBuildSkipsNvcc(string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);

        var first = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        Assert.True(first.Execute());
        var commandFile = Assert.Single(first.OutputFatbins).GetMetadata("NvccCommandFile");
        Assert.Equal(Assert.Single(first.OutputFatbins).ItemSpec + ".nvcc", commandFile);
        Assert.True(File.Exists(commandFile));
        Assert.Equal(1, CountNvccCompilations(ctx));

        var second = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        Assert.True(second.Execute());
        Assert.Equal(1, CountNvccCompilations(ctx));
        Assert.Equal(commandFile, Assert.Single(second.OutputFatbins).GetMetadata("NvccCommandFile"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("combined_fatbin")]
    [Scenario(TestScenario.HappyPath)]
    public void CompileCudaToFatbinTask_ArchitecturesChanged_RerunsNvcc(string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);

        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], combinedName).Execute());

        var second = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        second.TargetArchitectures = "compute_89,sm_89";
        Assert.True(second.Execute());

        Assert.Equal(2, CountNvccCompilations(ctx));
        var commandFile = Assert.Single(second.OutputFatbins).GetMetadata("NvccCommandFile");
        Assert.Contains("code=sm_89", File.ReadAllText(commandFile));
    }

    [Theory]
    [InlineData("")]
    [InlineData("combined_fatbin")]
    [Scenario(TestScenario.Boundary)]
    public void CompileCudaToFatbinTask_CommandRecordMissing_RerunsNvcc(string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);

        var first = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        Assert.True(first.Execute());
        var fatbin = Assert.Single(first.OutputFatbins).ItemSpec;
        File.Delete(fatbin + ".nvcc");

        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], combinedName).Execute());

        Assert.Equal(2, CountNvccCompilations(ctx));
        Assert.True(File.Exists(fatbin + ".nvcc"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CompileCudaToFatbinTask_NvccVersionChanged_RerunsNvcc()
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);
        ctx.Runner.VersionCheckOutput = "nvcc: NVIDIA (R) Cuda compiler driver\nBuild cuda_13.4.r13.4/compiler.1";

        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], combinedName: "").Execute());

        ctx.Runner.VersionCheckOutput = "nvcc: NVIDIA (R) Cuda compiler driver\nBuild cuda_13.5.r13.5/compiler.1";
        var second = ctx.CreateCudaTask(["kernel1.cu"], combinedName: "");
        Assert.True(second.Execute());

        Assert.Equal(2, CountNvccCompilations(ctx));
        Assert.EndsWith("Build cuda_13.5.r13.5/compiler.1",
            File.ReadAllText(Assert.Single(second.OutputFatbins).GetMetadata("NvccCommandFile")));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CompileCudaToFatbinTask_CombinedSourceAdded_RerunsNvcc()
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);
        CreateOldSource(ctx, "kernel2.cu");

        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], "combined_fatbin").Execute());
        Assert.True(ctx.CreateCudaTask(["kernel1.cu", "kernel2.cu"], "combined_fatbin").Execute());

        // kernel2.cu is older than the fatbin, so only the recorded source list shows that the bundle changed
        Assert.Equal(2, CountNvccCompilations(ctx));
    }

    [Theory]
    [InlineData("")]
    [InlineData("combined_fatbin")]
    [Scenario(TestScenario.HappyPath)]
    public void CompileCudaToFatbinTask_SourceEdited_RerunsNvcc(string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        var source = ctx.CreateDummySource("kernel1.cu", "// cuda source");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-10));
        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], combinedName).Execute());

        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(10));
        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], combinedName).Execute());

        Assert.Equal(2, CountNvccCompilations(ctx));
    }

    // nvcc succeeds but signing fails: the record of the earlier command must not match the new unsigned fatbin
    [Theory]
    [InlineData("")]
    [InlineData("combined_fatbin")]
    [Scenario(TestScenario.SadPath)]
    public void CompileCudaToFatbinTask_SigningFailsAfterNvcc_NextBuildRerunsNvcc(string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);
        var first = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        Assert.True(first.Execute());
        var commandFile = Assert.Single(first.OutputFatbins).GetMetadata("NvccCommandFile");

        // The command changes and nvcc runs, then the invalid key makes signing fail
        ctx.SetEnv("CURIUS_SIGNING_KEY", "not-a-key");
        var second = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        second.TargetArchitectures = "compute_89,sm_89";
        Assert.False(second.Execute());
        Assert.False(File.Exists(commandFile));

        ctx.SetEnv("CURIUS_SIGNING_KEY", null);
        var third = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        third.TargetArchitectures = "compute_89,sm_89";
        Assert.True(third.Execute());

        Assert.Equal(3, CountNvccCompilations(ctx));
    }

    [Theory]
    [InlineData("")]
    [InlineData("combined_fatbin")]
    [Scenario(TestScenario.SadPath)]
    public void CompileCudaToFatbinTask_NvccFails_RemovesTheOldRecord(string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);
        var first = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        Assert.True(first.Execute());
        var commandFile = Assert.Single(first.OutputFatbins).GetMetadata("NvccCommandFile");

        ctx.Runner.NextExitCode = 1;
        var second = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        second.TargetArchitectures = "compute_89,sm_89";
        Assert.False(second.Execute());

        Assert.False(File.Exists(commandFile));
    }

    // Changing the signing key re-signs the fatbin: the record holds the public key of the key in use
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CompileCudaToFatbinTask_SigningKeyChanged_RerunsNvcc()
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);
        Assert.True(ctx.CreateCudaTask(["kernel1.cu"], combinedName: "").Execute());

        ctx.SetEnv("CURIUS_SIGNING_KEY", new string('a', 64));
        var second = ctx.CreateCudaTask(["kernel1.cu"], combinedName: "");
        Assert.True(second.Execute());

        Assert.Equal(2, CountNvccCompilations(ctx));
        var record = File.ReadAllText(Assert.Single(second.OutputFatbins).GetMetadata("NvccCommandFile"));
        Assert.Contains("signing-key " + ArtifactHelper.GetSigningKeyFingerprint(), record);
    }

    [Theory]
    [InlineData("")]
    [InlineData("combined_fatbin")]
    [Scenario(TestScenario.HappyPath)]
    public void CompileCudaToFatbinTask_DefaultArchitectures_EmitSass86AndPtx86(string combinedName)
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);

        var task = ctx.CreateCudaTask(["kernel1.cu"], combinedName);
        Assert.True(task.Execute());

        var nvcc = Assert.Single(ctx.Runner.Invocations, IsNvccFatbinRun);
        Assert.Contains("-gencode arch=compute_86,code=sm_86 ", nvcc.Arguments);
        Assert.Contains("-gencode arch=compute_86,code=compute_86 ", nvcc.Arguments);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CompileCudaToFatbinTask_ExitCodeZeroWithWarnings_LogsMsBuildWarnings()
    {
        using var ctx = new CompileTaskTestContext();
        CreateOldSource(ctx);
        ctx.Runner.NextStandardOutput =
            @"C:\temp\kernel1.cu(102): warning #550-D: variable ""dummy"" was set but never used";

        var task = ctx.CreateCudaTask(["kernel1.cu"], combinedName: "");
        Assert.True(task.Execute());
        Assert.Contains(ctx.BuildEngine.LoggedWarnings, w => w.Contains("dummy") && w.Contains("550"));
    }

    private static void CreateOldSource(CompileTaskTestContext ctx, string fileName = "kernel1.cu")
    {
        var source = ctx.CreateDummySource(fileName, "// cuda source");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-10));
    }

    private static int CountNvccCompilations(CompileTaskTestContext ctx) =>
        ctx.Runner.Invocations.Count(IsNvccFatbinRun);

    private static bool IsNvccFatbinRun(ProcessStartInfo i) =>
        i.FileName.Contains("nvcc") && i.Arguments.Contains("--fatbin");
}
