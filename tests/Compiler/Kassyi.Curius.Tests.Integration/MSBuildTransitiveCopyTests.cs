using System.Reflection;
using FluentAssertions;
using Xunit.Abstractions;

namespace Kassyi.Curius.Tests.Integration;

[Category(TestCategory.Compiler)]
public class MSBuildTransitiveCopyTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _testRoot;
    private readonly string _repoRoot;

    public MSBuildTransitiveCopyTests(ITestOutputHelper output)
    {
        _output = output;
        _testRoot = Path.Combine(Path.GetTempPath(), "CuriusIntegrationTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testRoot);

        _repoRoot = RepositoryPaths.Root;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testRoot))
            {
                Directory.Delete(_testRoot, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _output.WriteLine($"Warning: Failed to delete temporary test directory '{_testRoot}': {ex.Message}");
        }
    }

    [Fact]
    public async Task Build_ConsumerReferencingProducer_CopiesNativeAssetsTransitivelyToConsumerOutput()
    {
        var producerDir = Path.Combine(_testRoot, "Producer");
        var consumerDir = Path.Combine(_testRoot, "Consumer");
        Directory.CreateDirectory(producerDir);
        Directory.CreateDirectory(consumerDir);

        var targetsPath = Path.Combine(_repoRoot, "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets");
        var taskAssemblyPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory, "Kassyi.Curius.Compiler.Tasks.dll");

        // 1. Create Producer
        var producerProject = $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <CuriusMockCompilation>true</CuriusMockCompilation>
            <CuriusCompilerTaskAssembly>{taskAssemblyPath}</CuriusCompilerTaskAssembly>
          </PropertyGroup>

          <ItemGroup>
            <!-- No manual Compile includes needed; files will be in obj folder -->
          </ItemGroup>

          <Import Project="{targetsPath}" />
        </Project>
        """;

        File.WriteAllText(Path.Combine(producerDir, "Producer.csproj"), producerProject);
        
        var producerObjDir = Path.Combine(producerDir, "obj", "Debug", "net10.0");
        Directory.CreateDirectory(producerObjDir);
        File.WriteAllText(Path.Combine(producerObjDir, "Dummy.cu"), "// Dummy CUDA");
        File.WriteAllText(Path.Combine(producerObjDir, "Dummy.cpp"),
            NativeUnitFixtures.ModuleHeader() + "// Dummy CPP");
        // The targets compile only the sources that the generator lists in this manifest
        File.WriteAllLines(Path.Combine(producerObjDir, "Kassyi.Curius.Kernels.artifacts"), ["Dummy.cu", "Dummy.cpp"]);

        // 2. Create Consumer
        var consumerProject = $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
          </PropertyGroup>

          <ItemGroup>
            <ProjectReference Include="..\Producer\Producer.csproj" />
          </ItemGroup>
        </Project>
        """;

        File.WriteAllText(Path.Combine(consumerDir, "Consumer.csproj"), consumerProject);

        // 3. Build Consumer
        var (exitCode, stdout, stderr) = await BuildProcessRunner.RunBuildAsync(consumerDir, "Consumer.csproj");

        exitCode.Should().Be(0, $"Consumer project build should succeed. STDOUT:\n{stdout}\nSTDERR:\n{stderr}");

        // 4. Assert assets are copied to Consumer output
        var consumerOutputDir = Path.Combine(consumerDir, "bin", "Debug", "net10.0");
        
        // From Dummy.cu
        File.Exists(Path.Combine(consumerOutputDir, "Dummy.cfatbin")).Should().BeTrue("Fatbin should be copied transitively");
        
        // From Dummy.cpp (Architecture suffixes x64 and arm64 should be generated in Mock mode if MultiTarget is true, or just host arch)
        // Since we didn't specify CuriusMultiTarget, it defaults to false and uses host arch (x64 typically).
        var cppArchs = new[] { "x64", "arm64" };
        var foundAnyDll = false;
        foreach (var arch in cppArchs)
        {
            if (File.Exists(Path.Combine(consumerOutputDir, $"Dummy_{arch}.dll")))
            {
                foundAnyDll = true;
                break;
            }
        }
        
        foundAnyDll.Should().BeTrue("Native DLL should be copied transitively");
    }

    [Fact]
    public async Task Build_MissingTaskAssembly_FailsBuildWithMsb4062()
    {
        var producerDir = Path.Combine(_testRoot, "ProducerFail");
        Directory.CreateDirectory(producerDir);

        var targetsPath = Path.Combine(_repoRoot, "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets");
        // Give a completely invalid path to the assembly to force MSBuild task failure.
        var taskAssemblyPath = Path.Combine(producerDir, "NonExistent.dll");

        var producerProject = $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <CuriusMockCompilation>true</CuriusMockCompilation>
            <CuriusCompilerTaskAssembly>{taskAssemblyPath}</CuriusCompilerTaskAssembly>
          </PropertyGroup>
          <Import Project="{targetsPath}" />
        </Project>
        """;

        File.WriteAllText(Path.Combine(producerDir, "ProducerFail.csproj"), producerProject);
        
        var producerObjDir = Path.Combine(producerDir, "obj", "Debug", "net10.0");
        Directory.CreateDirectory(producerObjDir);
        File.WriteAllText(Path.Combine(producerObjDir, "Dummy.cu"), "// Dummy CUDA");
        File.WriteAllLines(Path.Combine(producerObjDir, "Kassyi.Curius.Kernels.artifacts"), ["Dummy.cu"]);

        var (exitCode, stdout, stderr) = await BuildProcessRunner.RunBuildAsync(producerDir, "ProducerFail.csproj");

        exitCode.Should().NotBe(0, $"Build should fail when task assembly is invalid or missing. STDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        stdout.Should().Contain("MSB4062", $"MSBuild should report missing task assembly error. STDOUT:\n{stdout}\nSTDERR:\n{stderr}");
    }

    [Fact]
    public async Task Build_ConsumerReferencingSplitCpuProducer_CopiesSingleModuleDllTransitively()
    {
        var producerDir = Path.Combine(_testRoot, "ProducerSplit");
        var consumerDir = Path.Combine(_testRoot, "ConsumerSplit");
        Directory.CreateDirectory(producerDir);
        Directory.CreateDirectory(consumerDir);

        var targetsPath = Path.Combine(
            _repoRoot, "src", "Compiler", "Kassyi.Curius.Compiler", "build", "Kassyi.Curius.Compiler.targets");
        var taskAssemblyPath = Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory,
            "Kassyi.Curius.Compiler.Tasks.dll");

        File.WriteAllText(Path.Combine(producerDir, "ProducerSplit.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <CuriusMockCompilation>true</CuriusMockCompilation>
                <CuriusCompilerTaskAssembly>{taskAssemblyPath}</CuriusCompilerTaskAssembly>
              </PropertyGroup>
              <Import Project="{targetsPath}" />
            </Project>
            """);

        var producerObjDir = Path.Combine(producerDir, "obj", "Debug", "net10.0");
        Directory.CreateDirectory(producerObjDir);
        File.WriteAllText(Path.Combine(producerObjDir, "SplitMod.g.hpp"), "// header");
        File.WriteAllText(Path.Combine(producerObjDir, "SplitMod.g.cpp"),
            NativeUnitFixtures.ModuleHeader() + "// unit 0");
        File.WriteAllText(Path.Combine(producerObjDir, "SplitMod.1.g.cpp"),
            NativeUnitFixtures.ModuleHeader() + "// unit 1");
        File.WriteAllLines(
            Path.Combine(producerObjDir, "Kassyi.Curius.Kernels.artifacts"),
            ["SplitMod.g.cpp", "SplitMod.1.g.cpp"]);

        File.WriteAllText(Path.Combine(consumerDir, "ConsumerSplit.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="..\ProducerSplit\ProducerSplit.csproj" />
              </ItemGroup>
            </Project>
            """);

        var (exitCode, stdout, stderr) = await BuildProcessRunner.RunBuildAsync(consumerDir, "ConsumerSplit.csproj");
        exitCode.Should().Be(0, $"ConsumerSplit build should succeed. STDOUT:\n{stdout}\nSTDERR:\n{stderr}");

        var consumerOutputDir = Path.Combine(consumerDir, "bin", "Debug", "net10.0");
        Directory.GetFiles(consumerOutputDir, "SplitMod_*.dll").Should().ContainSingle();
        Directory.GetFiles(consumerOutputDir, "SplitMod.1_*.dll").Should().BeEmpty();
    }
}
