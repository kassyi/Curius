#nullable enable
using System.Linq;
using System.Reflection;
using FluentAssertions;
using Xunit.Abstractions;

namespace Kassyi.Curius.Tests.Integration;

/// <summary>
/// A publish without a build (<c>dotnet publish --no-build</c>) takes the fatbins and native modules that the last build
/// made. The projects use mock compilation and write the manifest themselves, as the generator would.
/// </summary>
[Category(TestCategory.Compiler)]
public class MSBuildPublishNoBuildTests : IDisposable
{
    private const string ManifestFileName = "Kassyi.Curius.Kernels.artifacts";
    private const string RecordFileName = "Kassyi.Curius.Kernels.modules";

    private static readonly string[] s_noBuild = ["-t:Publish", "-p:NoBuild=true"];

    private readonly ITestOutputHelper _output;
    private readonly string _root;

    public MSBuildPublishNoBuildTests(ITestOutputHelper output)
    {
        _output = output;
        _root = Path.Combine(Path.GetTempPath(), "CuriusIntegrationTests", Guid.NewGuid().ToString("N"));
        WriteProject("Producer", reference: null);
    }

    private string ProducerObj => Path.Combine(_root, "Producer", "obj", "Debug", "net10.0");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _output.WriteLine($"Warning: Failed to delete temporary test directory '{_root}': {ex.Message}");
        }
    }

    // The modules of the project itself and of a referenced project, the same set that a publish with a build gives
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Publish_NoBuild_CopiesTheModulesOfTheLastBuild()
    {
        WriteProject("Consumer", reference: "Producer");
        WriteSources("Producer", "X.g.cu", "Y.g.cpp");
        WriteSources("Consumer", "Z.g.cpp");

        await RunAsync("Consumer", "-t:Publish");
        var withBuild = PublishedModules("Consumer");
        Directory.Delete(PublishDirectory("Consumer"), true);
        await RunAsync("Consumer", s_noBuild);

        withBuild.Should().HaveCount(3);
        PublishedModules("Consumer").Should().Equal(withBuild);
    }

    // A module of an earlier build is not in the record of the last one
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Publish_NoBuildAfterDialectSwitch_CopiesOnlyTheNewModule()
    {
        WriteSources("Producer", "X.g.cpp");
        await RunAsync("Producer");
        WriteSources("Producer", "X.g.cu");
        await RunAsync("Producer");

        await RunAsync("Producer", s_noBuild);

        PublishedModules("Producer").Should().Equal("X.cfatbin");
    }

    // A build that skips both compilers, as on a machine without them, has no module, and neither has its publish
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Publish_NoBuildAfterSkippedCompilation_Succeeds()
    {
        WriteSources("Producer", "X.g.cu", "Y.g.cpp");
        await RunAsync("Producer", "-p:CuriusSkipCudaCompilation=true", "-p:CuriusSkipCpuCompilation=true");

        await RunAsync("Producer", s_noBuild);

        PublishedModules("Producer").Should().BeEmpty();
    }

    // UseArtifactsOutput makes the intermediate output path absolute
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Publish_NoBuildWithAbsoluteIntermediatePath_CopiesTheModule()
    {
        var obj = Path.Combine(_root, "artifacts", "obj") + Path.DirectorySeparatorChar;
        WriteSourcesTo(obj, "Y.g.cu");
        var intermediatePath = $"-p:IntermediateOutputPath={obj}";
        await RunAsync("Producer", intermediatePath);

        await RunAsync("Producer", [.. s_noBuild, intermediatePath]);

        PublishedModules("Producer").Should().Equal("Y.cfatbin");
    }

    // An IDE asks for the items to copy in a design-time build, which compiles nothing: the record must stay
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Publish_NoBuildAfterDesignTimeBuild_CopiesTheModule()
    {
        WriteSources("Producer", "X.g.cu");
        await RunAsync("Producer");
        await RunAsync("Producer", "-t:GetCopyToOutputDirectoryItems", "-p:DesignTimeBuild=true");

        await RunAsync("Producer", s_noBuild);

        PublishedModules("Producer").Should().Equal("X.cfatbin");
    }

    // Without the record (a build by an older version of the package) the publish stops instead of leaving modules out
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Publish_NoBuildWithoutRecord_Fails()
    {
        WriteSources("Producer", "Y.g.cpp");
        await RunAsync("Producer");
        File.Delete(Path.Combine(ProducerObj, RecordFileName));

        var result = await BuildProcessRunner.RunBuildAsync(
            Path.Combine(_root, "Producer"), "Producer.csproj", extraArguments: s_noBuild);

        result.ExitCode.Should().NotBe(0);
        result.Stdout.Should().Contain(RecordFileName);
    }

    private void WriteProject(string name, string? reference)
    {
        var directory = Path.Combine(_root, name);
        Directory.CreateDirectory(directory);
        var targetsPath = RepositoryPaths.Combine(
            "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets");
        var taskAssemblyPath = Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory,
            "Kassyi.Curius.Compiler.Tasks.dll");
        var referenceItem = reference is null
            ? ""
            : $"""<ProjectReference Include="../{reference}/{reference}.csproj" />""";
        File.WriteAllText(Path.Combine(directory, $"{name}.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <CuriusMockCompilation>true</CuriusMockCompilation>
                <CuriusCompilerTaskAssembly>{taskAssemblyPath}</CuriusCompilerTaskAssembly>
              </PropertyGroup>
              <ItemGroup>{referenceItem}</ItemGroup>
              <Import Project="{targetsPath}" />
            </Project>
            """);
    }

    private void WriteSources(string project, params string[] names) =>
        WriteSourcesTo(Path.Combine(_root, project, "obj", "Debug", "net10.0"), names);

    private static void WriteSourcesTo(string obj, params string[] names)
    {
        Directory.CreateDirectory(obj);
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(obj, name), "// source");
        }

        File.WriteAllLines(Path.Combine(obj, ManifestFileName), names);
    }

    private async Task RunAsync(string project, params string[] arguments)
    {
        var (exitCode, stdout, stderr) = await BuildProcessRunner.RunBuildAsync(
            Path.Combine(_root, project), $"{project}.csproj", extraArguments: arguments);
        exitCode.Should().Be(0, $"STDOUT:\n{stdout}\nSTDERR:\n{stderr}");
    }

    private string PublishDirectory(string project) =>
        Path.Combine(_root, project, "bin", "Debug", "net10.0", "publish");

    // A fatbin is <stem>.cfatbin and a native module is <stem>_<architecture>.dll
    private string[] PublishedModules(string project) =>
        new DirectoryInfo(PublishDirectory(project)).GetFiles()
            .Select(static file => file.Name)
            .Where(static name => name.EndsWith(".cfatbin", StringComparison.Ordinal)
                || name.EndsWith("_x64.dll", StringComparison.Ordinal)
                || name.EndsWith("_arm64.dll", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
}
