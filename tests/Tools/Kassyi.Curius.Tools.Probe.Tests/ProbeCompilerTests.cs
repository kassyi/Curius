#nullable enable

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests that only a compiler that the records of the build name is reported.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public sealed class ProbeCompilerTests
{
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("MSVC", "cl.exe")]
    [InlineData("clang-cl", "clang-cl.exe")]
    [InlineData("g++", "g++", "g++")]
    [InlineData(null, "g++", "clang++")]
    [InlineData(null, "g++", null)]
    [InlineData(null)]
    public void Read_RecordsOfTheBuild_NamesTheOneCompilerOfAll(string? expected, params string?[] compilers)
    {
        using var directory = new TemporaryDirectory();
        for (int i = 0; i < compilers.Length; i++)
        {
            string folder = Directory.CreateDirectory(Path.Combine(directory.FullPath, "x64", $"{i}")).FullName;
            string compiler = compilers[i] is { } name ? $"compiler={Path.Combine(folder, name)}\n" : string.Empty;
            File.WriteAllText(
                Path.Combine(folder, "a.obj.record"), $"version=2\narch=x64\n{compiler}compiler-version=1\n");
        }

        // mutant: the first record decides alone
        Assert.Equal(expected, ProbeCompiler.Read(directory.FullPath));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Read_NoDirectory_NamesNone()
    {
        using var directory = new TemporaryDirectory();

        Assert.Null(ProbeCompiler.Read(Path.Combine(directory.FullPath, "none")));
    }
}
