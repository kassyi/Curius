#nullable enable
using System.Reflection;
using FluentAssertions;
using Xunit.Abstractions;

namespace Kassyi.Curius.Tests.Integration;

/// <summary>
/// The runtime DLL of the native compiler (<c>libomp.dll</c> of clang-cl) on its way to the output and publish folders
/// of an application that references two kernel projects. The native compile is mocked and a target of the test projects
/// names the DLL in place of the task, so the tests need no LLVM and run on every OS.
/// </summary>
[Category(TestCategory.Compiler)]
public class MSBuildNativeRuntimeLibraryTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _testRoot;
    private readonly string _appDir;

    public MSBuildNativeRuntimeLibraryTests(ITestOutputHelper output)
    {
        _output = output;
        _testRoot = Path.Combine(Path.GetTempPath(), "CuriusIntegrationTests", Guid.NewGuid().ToString("N"));
        _appDir = Path.Combine(_testRoot, "App");
        WriteKernelProject("LibA");
        WriteKernelProject("LibB");
        WriteRuntimeLibrary("llvm1", "first", new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        WriteRuntimeLibrary("llvm2", "older", new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(_appDir);
        File.WriteAllText(Path.Combine(_appDir, "App.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../LibA/LibA.csproj" />
                <ProjectReference Include="../LibB/LibB.csproj" />
              </ItemGroup>
            </Project>
            """);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_testRoot, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _output.WriteLine($"Warning: Failed to delete temporary test directory '{_testRoot}': {ex.Message}");
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Publish_TwoKernelProjectsWithOneRuntimeLibrary_PublishesItOnce()
    {
        var result = await BuildAsync("llvm1", "-t:Publish");

        result.ExitCode.Should().Be(0, Describe(result));
        var publishDir = Path.Combine(_appDir, "bin", "Debug", "net10.0", "publish");
        File.ReadAllText(Path.Combine(publishDir, "libomp.dll")).Should().Be("first");
        Directory.GetFiles(publishDir, "LibA_*.dll").Should().ContainSingle();
        Directory.GetFiles(publishDir, "LibB_*.dll").Should().ContainSingle();
    }

    // The two projects record the same file of the toolchain, so a publish without a build also has one copy
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task PublishNoBuild_TwoKernelProjectsWithOneRuntimeLibrary_PublishesItOnce()
    {
        var build = await BuildAsync("llvm1");
        build.ExitCode.Should().Be(0, Describe(build));

        var result = await BuildAsync("llvm1", "-t:Publish", "-p:NoBuild=true");

        result.ExitCode.Should().Be(0, Describe(result));
        var publishDir = Path.Combine(_appDir, "bin", "Debug", "net10.0", "publish");
        File.ReadAllText(Path.Combine(publishDir, "libomp.dll")).Should().Be("first");
        Directory.GetFiles(publishDir, "LibA_*.dll").Should().ContainSingle();
        Directory.GetFiles(publishDir, "LibB_*.dll").Should().ContainSingle();
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Build_RuntimeLibraryReplacedByAnOlderOne_CopiesTheOlderOne()
    {
        var first = await BuildAsync("llvm1");
        first.ExitCode.Should().Be(0, Describe(first));
        var second = await BuildAsync("llvm2");
        second.ExitCode.Should().Be(0, Describe(second));

        foreach (var project in new[] { "App", "LibA", "LibB" })
        {
            var copy = Path.Combine(_testRoot, project, "bin", "Debug", "net10.0", "libomp.dll");
            File.ReadAllText(copy).Should().Be("older", project);
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Clean_AfterABuild_DeletesTheCopyOfTheRuntimeLibrary()
    {
        var build = await BuildAsync("llvm1");
        build.ExitCode.Should().Be(0, Describe(build));
        var clean = await BuildAsync("llvm1", "-t:Clean");
        clean.ExitCode.Should().Be(0, Describe(clean));

        File.Exists(Path.Combine(_testRoot, "LibA", "bin", "Debug", "net10.0", "libomp.dll")).Should().BeFalse();
    }

    private void WriteRuntimeLibrary(string installation, string content, DateTime lastWriteTimeUtc)
    {
        var path = Path.Combine(_testRoot, installation, "libomp.dll");
        Directory.CreateDirectory(Path.Combine(_testRoot, installation));
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, lastWriteTimeUtc);
    }

    private void WriteKernelProject(string name)
    {
        var targetsPath = RepositoryPaths.Combine(
            "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets"
        );
        var taskAssemblyPath = Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory,
            "Kassyi.Curius.Compiler.Tasks.dll"
        );
        var projectDir = Path.Combine(_testRoot, name);
        var objDir = Path.Combine(projectDir, "obj", "Debug", "net10.0");
        Directory.CreateDirectory(objDir);
        File.WriteAllText(Path.Combine(objDir, name + ".cpp"), NativeUnitFixtures.ModuleHeader() + "// kernel");
        File.WriteAllLines(Path.Combine(objDir, "Kassyi.Curius.Kernels.artifacts"), [name + ".cpp"]);
        File.WriteAllText(Path.Combine(projectDir, name + ".csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <CuriusMockCompilation>true</CuriusMockCompilation>
                <CuriusCompilerTaskAssembly>{taskAssemblyPath}</CuriusCompilerTaskAssembly>
              </PropertyGroup>
              <Import Project="{targetsPath}" />
              <Target Name="NameRuntimeLibrary" AfterTargets="CuriusCompileCpu">
                <ItemGroup>
                  <_CuriusNativeRuntimeLibraries Include="../$(TestLlvm)/libomp.dll" />
                </ItemGroup>
              </Target>
            </Project>
            """);
    }

    private Task<BuildResult> BuildAsync(string installation, params string[] extraArguments) =>
        BuildProcessRunner.RunBuildAsync(
            _appDir, "App.csproj", extraArguments: [$"-p:TestLlvm={installation}", .. extraArguments]
        );

    private static string Describe(BuildResult result) =>
        $"STDOUT:\n{result.Stdout}\nSTDERR:\n{result.Stderr}";
}
