using FluentAssertions;
using Xunit.Abstractions;

namespace Kassyi.Curius.Tests.Integration;

/// <summary>
/// Builds a small generator and a project that uses it with the repository's <c>Directory.Build.targets</c>, which
/// passes an analyzer to the compiler from a folder named after its content.
/// </summary>
[Category(TestCategory.Compiler)]
public sealed class MSBuildAnalyzerContentTests : IDisposable
{
    private const string UserProject = "User.csproj";

    private readonly ITestOutputHelper _output;
    private readonly string _testRoot;
    private readonly string _userDir;

    public MSBuildAnalyzerContentTests(ITestOutputHelper output)
    {
        _output = output;
        _testRoot = Path.Combine(Path.GetTempPath(), "CuriusIntegrationTests", Guid.NewGuid().ToString("N"));
        _userDir = Path.Combine(_testRoot, "User");
        Directory.CreateDirectory(Path.Combine(_testRoot, "Library"));
        Directory.CreateDirectory(_userDir);

        var targets = "Directory.Build.targets";
        File.Copy(RepositoryPaths.Combine(targets), Path.Combine(_testRoot, targets));
        // The copy of the compiler that the same file makes per user is not what these tests are about
        File.WriteAllText(Path.Combine(_testRoot, "Directory.Build.props"), """
            <Project>
              <PropertyGroup>
                <CuriusCompilerCopy>false</CuriusCompilerCopy>
              </PropertyGroup>
            </Project>
            """);
        foreach (var generator in new[] { "Generator", "OtherGenerator" })
        {
            Directory.CreateDirectory(Path.Combine(_testRoot, generator));
            File.WriteAllText(Path.Combine(_testRoot, generator, $"{generator}.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>netstandard2.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="5.9.0" PrivateAssets="all" />
                  </ItemGroup>
                </Project>
                """);
        }

        File.WriteAllText(Path.Combine(_testRoot, "Library", "Library.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_userDir, UserProject), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="..\Generator\Generator.csproj;..\OtherGenerator\OtherGenerator.csproj"
                                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
                <ProjectReference Include="..\Library\Library.csproj" />
              </ItemGroup>
            </Project>
            """);
        WriteGenerator("first");
        WriteGenerator("other", "OtherGenerator", "Other.g.cs");
        WriteLibrary(1);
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

    // With a change in the body of a library method as well, as when a mutant of the compiler is followed by one of the
    // runtime: the reference assembly stays the same, so the library gives the user no reason to compile
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public async Task Build_GeneratorBackToAnEarlierContent_GeneratesTheEarlierCode(bool changesTheLibrary)
    {
        await BuildAsync();
        ReadGeneratedCode().Should().Contain("first");

        WriteGenerator("second");
        await BuildAsync();
        ReadGeneratedCode().Should().Contain("second");

        WriteGenerator("first");
        if (changesTheLibrary)
        {
            WriteLibrary(2);
        }

        await BuildAsync();
        ReadGeneratedCode().Should().Contain("first");
        Directory.Exists(Path.Combine(_testRoot, "obj", "analyzers")).Should().BeTrue("the analyzers come from there");
    }

    // After a change of one generator of two: its copy is new in the build before, and an old one afterwards
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Build_NothingChanged_DoesNotCompileAgain()
    {
        await BuildAsync();
        WriteGenerator("second");
        await BuildAsync();
        ReadGeneratedCode().Should().Contain("second");
        var assembly = Path.Combine(_userDir, "obj", "Debug", "net10.0", "User.dll");
        var compiledAt = File.GetLastWriteTimeUtc(assembly);

        await BuildAsync();

        File.Exists(assembly).Should().BeTrue();
        File.GetLastWriteTimeUtc(assembly).Should().Be(compiledAt);
    }

    private async Task BuildAsync()
    {
        var (exitCode, stdout, stderr) = await BuildProcessRunner.RunBuildAsync(_userDir, UserProject);
        exitCode.Should().Be(0, $"the build should succeed. STDOUT:\n{stdout}\nSTDERR:\n{stderr}");
    }

    private string ReadGeneratedCode()
    {
        var files = Directory.GetFiles(_userDir, "Version.g.cs", SearchOption.AllDirectories);
        return File.ReadAllText(files.Should().ContainSingle().Which);
    }

    private void WriteGenerator(string version, string project = "Generator", string file = "Version.g.cs") =>
        File.WriteAllText(Path.Combine(_testRoot, project, "VersionGenerator.cs"), $$"""
            using Microsoft.CodeAnalysis;

            [Generator]
            public sealed class VersionGenerator : IIncrementalGenerator
            {
                public void Initialize(IncrementalGeneratorInitializationContext context) =>
                    context.RegisterPostInitializationOutput(output => output.AddSource("{{file}}", "// {{version}}"));
            }
            """);

    private void WriteLibrary(int value) =>
        File.WriteAllText(Path.Combine(_testRoot, "Library", "Library.cs"),
            $"public static class Library {{ public static int Value() => {value}; }}");
}
