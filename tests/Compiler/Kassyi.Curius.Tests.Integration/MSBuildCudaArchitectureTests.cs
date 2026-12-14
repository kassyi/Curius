#nullable enable
using System.Reflection;
using FluentAssertions;
using Xunit.Abstractions;

namespace Kassyi.Curius.Tests.Integration;

/// <summary>
/// Kassyi.Curius.Compiler.targets checks <c>CuriusTargetArchitectures</c> in every build, also when the CUDA
/// compilation is skipped (<c>CURIUS_TEST_NO_CUDA</c>, <c>CuriusSkipCudaCompilation</c>) and when the project has no
/// kernels: a malformed entry fails the build with error CURI5004.
/// </summary>
[Category(TestCategory.Compiler)]
public class MSBuildCudaArchitectureTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _projectDir;

    public MSBuildCudaArchitectureTests(ITestOutputHelper output)
    {
        _output = output;
        _projectDir = Path.Combine(Path.GetTempPath(), "CuriusIntegrationTests", Guid.NewGuid().ToString("N"), "Arch");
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

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Build_MalformedEntryWithoutCuda_FailsWithCuri5004()
    {
        WriteProject("compute_86,sm_86;sm89", extraProperties: "");

        var result = await BuildWithoutCudaAsync();

        result.ExitCode.Should().NotBe(0, Describe(result));
        result.Stdout.Should().Contain("error CURI5004: CuriusTargetArchitectures entry 'sm89'");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Build_MalformedEntryWithCudaCompilationSkipped_FailsWithCuri5004()
    {
        WriteProject("sm_89,compute_89", "<CuriusSkipCudaCompilation>true</CuriusSkipCudaCompilation>");

        var result = await BuildWithoutCudaAsync();

        result.ExitCode.Should().NotBe(0, Describe(result));
        result.Stdout.Should().Contain("error CURI5004: CuriusTargetArchitectures entry 'sm_89,compute_89'");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Build_ValidEntriesWithoutCuda_Succeeds()
    {
        WriteProject("sm_89;compute_86,sm_86;compute_90", extraProperties: "");

        var result = await BuildWithoutCudaAsync();

        result.ExitCode.Should().Be(0, Describe(result));
        result.Stdout.Should().NotContain("CURI5004");
    }

    private void WriteProject(string architectures, string extraProperties)
    {
        var targetsPath = RepositoryPaths.Combine(
            "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets"
        );
        var taskAssemblyPath = Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory,
            "Kassyi.Curius.Compiler.Tasks.dll"
        );
        File.WriteAllText(Path.Combine(_projectDir, "Arch.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <CuriusCompilerTaskAssembly>{taskAssemblyPath}</CuriusCompilerTaskAssembly>
                <CuriusTargetArchitectures>{architectures}</CuriusTargetArchitectures>
                {extraProperties}
              </PropertyGroup>
              <Import Project="{targetsPath}" />
            </Project>
            """);
    }

    private Task<BuildResult> BuildWithoutCudaAsync() =>
        BuildProcessRunner.RunBuildAsync(
            _projectDir,
            "Arch.csproj",
            new Dictionary<string, string?> { ["CURIUS_TEST_NO_CUDA"] = "1" }
        );

    private static string Describe(BuildResult result) =>
        $"STDOUT:\n{result.Stdout}\nSTDERR:\n{result.Stderr}";
}
