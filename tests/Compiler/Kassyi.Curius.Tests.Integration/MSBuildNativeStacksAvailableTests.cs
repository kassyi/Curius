#nullable enable
using FluentAssertions;
using Xunit.Abstractions;

namespace Kassyi.Curius.Tests.Integration;

// What the targets file computes for CuriusNativeStacksAvailable: false for each build that the stack runtime stops
// with #error (AddressSanitizer on Windows beyond x64, and every host other than Windows and x86-64 Linux)
[Category(TestCategory.Compiler)]
public class MSBuildNativeStacksAvailableTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _projectDir;

    public MSBuildNativeStacksAvailableTests(ITestOutputHelper output)
    {
        _output = output;
        _projectDir = Path.Combine(
            Path.GetTempPath(), "CuriusIntegrationTests", Guid.NewGuid().ToString("N"), "StacksAvailable");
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
    [InlineData("true", "false", "X64", "false", "", "true")]
    [InlineData("true", "false", "X64", "false", "address", "true")]
    [InlineData("true", "false", "X64", "true", "undefined", "true")]
    [InlineData("true", "false", "X64", "true", "address", "false")]
    [InlineData("true", "false", "Arm64", "false", "", "true")]
    [InlineData("true", "false", "Arm64", "false", "Address", "false")]
    [InlineData("false", "true", "X64", "false", "", "true")]
    [InlineData("false", "true", "X64", "true", "", "false")]
    [InlineData("false", "true", "Arm64", "false", "", "false")]
    [InlineData("false", "false", "X64", "false", "", "false")]
    [Scenario(TestScenario.Boundary)]
    public async Task Build_EachHostAndTarget_ComputesWhetherStacksExist(
        string isWindows,
        string isLinux,
        string architecture,
        string multiTarget,
        string sanitizers,
        string expected)
    {
        WriteProject();

        var result = await BuildProcessRunner.RunBuildAsync(
            _projectDir,
            "Stacks.csproj",
            new Dictionary<string, string?> { ["CURIUS_TEST_NO_CUDA"] = "1" },
            [
                "-t:PrintStacksAvailable",
                $"-p:_CuriusHostIsWindows={isWindows}",
                $"-p:_CuriusHostIsLinux={isLinux}",
                $"-p:_CuriusHostArchitecture={architecture}",
                $"-p:CuriusMultiTarget={multiTarget}",
                $"-p:CuriusNativeSanitizers={sanitizers}"
            ]);

        var describe = $"STDOUT:\n{result.Stdout}\nSTDERR:\n{result.Stderr}";
        result.ExitCode.Should().Be(0, describe);
        result.Stdout.Should().Contain($"StacksAvailable=[{expected}]", describe);
    }

    [Theory]
    [InlineData("Native", "", true)]
    [InlineData("Native", "statemachine", true)]
    [InlineData("Native", "Stack", true)]
    [InlineData("Native", "Stacks", false)]
    [InlineData("Managed", "", true)]
    [InlineData("Managed", "statemachine", true)]
    [InlineData("Managed", "Stack", true)]
    [InlineData("Managed", "Stacks", false)]
    [Scenario(TestScenario.SadPath)]
    public async Task Build_BarrierModelProperty_RefusesAnUnknownValue(string path, string value, bool isValid)
    {
        WriteProject();

        var result = await BuildProcessRunner.RunBuildAsync(
            _projectDir,
            "Stacks.csproj",
            new Dictionary<string, string?> { ["CURIUS_TEST_NO_CUDA"] = "1" },
            [
                $"-t:CuriusValidate{path}BarrierModel",
                $"-p:Curius{path}BarrierModel={value}"
            ]);

        var describe = $"STDOUT:\n{result.Stdout}\nSTDERR:\n{result.Stderr}";
        (result.ExitCode == 0).Should().Be(isValid, describe);
        if (!isValid)
        {
            (result.Stdout + result.Stderr).Should()
                .Contain($"Curius{path}BarrierModel value '{value}' is invalid", describe);
        }
    }

    private void WriteProject()
    {
        var targetsPath = RepositoryPaths.Combine(
            "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets"
        );
        File.WriteAllText(Path.Combine(_projectDir, "Stacks.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <Import Project="{targetsPath}" />
              <Target Name="PrintStacksAvailable">
                <Message Importance="high" Text="StacksAvailable=[$(CuriusNativeStacksAvailable)]" />
              </Target>
            </Project>
            """);
    }
}
