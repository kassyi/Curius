#nullable enable
using System.Reflection;
using FluentAssertions;
using Xunit.Abstractions;

namespace Kassyi.Curius.Tests.Integration;

[Category(TestCategory.Compiler)]
public class MSBuildNativeCompilerTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _projectDir;

    public MSBuildNativeCompilerTests(ITestOutputHelper output)
    {
        _output = output;
        _projectDir = Path.Combine(
            Path.GetTempPath(), "CuriusIntegrationTests", Guid.NewGuid().ToString("N"), "NativeCompiler");
        Directory.CreateDirectory(_projectDir);
    }

    public void Dispose()
    {
        var root = Path.GetDirectoryName(_projectDir) ?? _projectDir;
        try
        {
            Directory.Delete(root, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _output.WriteLine($"Warning: Failed to delete temporary test directory '{root}': {ex.Message}");
        }
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("Msvc", "")]
    [InlineData("ClangCl", "")]
    [InlineData(" clangcl ", "X86-64")]
    [InlineData("ClangCl", "x86-64-v3")]
    [InlineData("ClangCl", "x86-64-v4")]
    [Scenario(TestScenario.HappyPath)]
    public async Task Build_ValidNativeCompiler_Succeeds(string compiler, string instructionSet)
    {
        WriteProject(compiler, instructionSet);

        var result = await BuildAsync();

        result.ExitCode.Should().Be(0, Describe(result));
        result.Stdout.Should().NotContain("is invalid");
    }

    [Theory]
    [InlineData("clang-cl", "", "CuriusNativeCompiler value 'clang-cl' is invalid. " +
        "Supported values are 'Msvc' and 'ClangCl'.")]
    [InlineData("Gcc", "", "CuriusNativeCompiler value 'Gcc' is invalid. " +
        "Supported values are 'Msvc' and 'ClangCl'.")]
    [InlineData("ClangCl", "x86-64-v2", "CuriusNativeInstructionSet value 'x86-64-v2' is invalid. " +
        "Supported values are 'x86-64', 'x86-64-v3' and 'x86-64-v4'.")]
    [InlineData("ClangCl", "native", "CuriusNativeInstructionSet value 'native' is invalid. " +
        "Supported values are 'x86-64', 'x86-64-v3' and 'x86-64-v4'.")]
    [Scenario(TestScenario.SadPath)]
    public async Task Build_InvalidNativeCompiler_FailsWithTargetsError(
        string compiler, string instructionSet, string message)
    {
        WriteProject(compiler, instructionSet);

        var result = await BuildAsync();

        result.ExitCode.Should().NotBe(0, Describe(result));
        result.Stdout.Should().Contain(message, Describe(result));
    }

    // The path reaches the compile task: the error names the only place that was searched
    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.SadPath)]
    public async Task Build_ClangClPathWithoutACompiler_FailsWithThePath()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "clang-cl builds the native module on Windows only.");
        WriteProject("ClangCl", "x86-64-v3", skipCpuCompilation: false);
        var objDir = Path.Combine(_projectDir, "obj", "Debug", "net10.0");
        Directory.CreateDirectory(objDir);
        File.WriteAllText(Path.Combine(objDir, "Kernel.cpp"), NativeUnitFixtures.ModuleHeader() + "// kernel");
        File.WriteAllLines(Path.Combine(objDir, "Kassyi.Curius.Kernels.artifacts"), ["Kernel.cpp"]);
        var missing = Path.Combine(_projectDir, "missing", "clang-cl.exe");

        var result = await BuildAsync($"-p:CuriusClangClPath={missing}");

        result.Stdout.Should().Contain("CURI5007", Describe(result));
        result.Stdout.Should().Contain(missing, Describe(result));
    }

    private void WriteProject(string compiler, string instructionSet, bool skipCpuCompilation = true)
    {
        var targetsPath = RepositoryPaths.Combine(
            "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets"
        );
        var taskAssemblyPath = Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory,
            "Kassyi.Curius.Compiler.Tasks.dll"
        );
        File.WriteAllText(Path.Combine(_projectDir, "Class1.cs"), "internal static class Class1 {}\n");
        File.WriteAllText(Path.Combine(_projectDir, "NativeCompiler.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <CuriusCompilerTaskAssembly>{taskAssemblyPath}</CuriusCompilerTaskAssembly>
                <CuriusNativeCompiler>{compiler}</CuriusNativeCompiler>
                <CuriusNativeInstructionSet>{instructionSet}</CuriusNativeInstructionSet>
                <CuriusSkipCudaCompilation>true</CuriusSkipCudaCompilation>
                <CuriusSkipCpuCompilation>{(skipCpuCompilation ? "true" : "false")}</CuriusSkipCpuCompilation>
              </PropertyGroup>
              <Import Project="{targetsPath}" />
            </Project>
            """);
    }

    private Task<BuildResult> BuildAsync(params string[] extraArguments) =>
        BuildProcessRunner.RunBuildAsync(
            _projectDir,
            "NativeCompiler.csproj",
            new Dictionary<string, string?> { ["CURIUS_TEST_NO_CUDA"] = "1" },
            extraArguments: extraArguments
        );

    private static string Describe(BuildResult result) =>
        $"STDOUT:\n{result.Stdout}\nSTDERR:\n{result.Stderr}";
}
