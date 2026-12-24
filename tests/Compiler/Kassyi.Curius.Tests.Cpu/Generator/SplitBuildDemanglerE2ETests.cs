#nullable enable

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Kassyi.Curius.Cpu;
using Kassyi.Curius.Naming;
using Kassyi.Curius.Tests.Cpu.Core;

namespace Kassyi.Curius.Tests.Cpu.Generator;

[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public sealed class SplitBuildDemanglerE2ETests
{
    private const string ModuleStem =
        "Kassyi.Curius.Kernels_Kassyi_x00002eCurius_x00002eTests_x00002eCpu";
    private const string ManifestFileName = "Kassyi.Curius.Kernels.artifacts";
    private const string PartitionFileName = ModuleStem + ".partition.json";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Manifest_SplitCpuBuild_ListsEveryUnitAndNotTheHeader()
    {
        var (_, unitCount, manifestLines) = ReadSplitBuild();

        Assert.Equal(unitCount, manifestLines.Length);
        Assert.Equal($"{ModuleStem}.g.cpp", manifestLines[0]);
        for (var i = 1; i < unitCount; i++)
        {
            Assert.Equal($"{ModuleStem}.{i}.g.cpp", manifestLines[i]);
        }

        Assert.DoesNotContain(
            manifestLines,
            static line => line.EndsWith(".g.hpp", StringComparison.OrdinalIgnoreCase));
    }

    // The build task reads the line from every unit and refuses units that disagree; the header has none
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Units_SplitCpuBuild_CarryOneNativeStacksLineOnLine2AndTheHeaderNone()
    {
        var (objDir, _, manifestLines) = ReadSplitBuild();

        foreach (var unitFileName in manifestLines)
        {
            var lines = File.ReadLines(Path.Combine(objDir, unitFileName)).Take(2).ToArray();
            Assert.StartsWith(CuriusNameEncoding.SymbolHeaderPrefix, lines[0], StringComparison.Ordinal);
            Assert.True(NativeStacksLine.TryParse(lines[1].AsSpan(), out var runsOnNativeStacks), lines[1]);
            Assert.Equal(RunsKernelsOnNativeStacks(), runsOnNativeStacks);
        }

        var header = File.ReadAllText(Path.Combine(objDir, $"{ModuleStem}.g.hpp"));
        Assert.DoesNotContain(NativeStacksLine.Marker, header, StringComparison.Ordinal);
    }

    // Under Auto the module holds the kernels that only the stacks keep (AutoCpuModelKernels), so it runs on them
    private static bool RunsKernelsOnNativeStacks()
    {
#if CURIUS_AUTO_STACKS
        return true;
#else
        return NativeStackTests.IsStackBuild();
#endif
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void HeaderSymbolFile_SplitCpuBuild_MatchesTheHeaderHashAndHoldsTheErrorSites()
    {
        var (objDir, _, _) = ReadSplitBuild();

        var (headerCsymText, headerHash) = ReadVerifiedSymbolFile(Path.Combine(objDir, $"{ModuleStem}.g.hpp"));

        Assert.NotEmpty(CuriusNameEncoding.ParseErrorSitesFromSymbolFile(headerCsymText, headerHash));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void UnitSymbolFiles_SplitCpuBuild_MatchTheUnitHashesAndHoldNoErrorSites()
    {
        var (objDir, _, manifestLines) = ReadSplitBuild();

        foreach (var unitFileName in manifestLines)
        {
            var (unitCsymText, unitHash) = ReadVerifiedSymbolFile(Path.Combine(objDir, unitFileName));

            Assert.Empty(CuriusNameEncoding.ParseErrorSitesFromSymbolFile(unitCsymText, unitHash));
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Demangler_SplitCpuBuild_DecodesAKernelOutsideUnitZeroAndAHeaderSymbol()
    {
        var (objDir, _, manifestLines) = ReadSplitBuild();
        var (nonZeroUnitKernelCpp, nonZeroUnitKernelCs) = manifestLines
            .Skip(1)
            .SelectMany(unitFileName => ReadSymbols(Path.Combine(objDir, unitFileName)))
            .FirstOrDefault(static pair =>
                pair.Key.StartsWith(CuriusNameEncoding.KernelPrefix, StringComparison.Ordinal));
        Assert.NotNull(nonZeroUnitKernelCpp);
        Assert.NotNull(nonZeroUnitKernelCs);
        var (headerSymbolCpp, headerSymbolCs) = ReadSymbols(Path.Combine(objDir, $"{ModuleStem}.g.hpp"))
            .FirstOrDefault(static pair =>
                pair.Key.StartsWith(CuriusNameEncoding.FunctionPrefix, StringComparison.Ordinal) ||
                pair.Key.StartsWith(CuriusNameEncoding.TypePrefix, StringComparison.Ordinal));

        var syntheticLog = headerSymbolCpp is not null
            ? $"error in {nonZeroUnitKernelCpp}: call to {headerSymbolCpp} failed\n"
            : $"error in {nonZeroUnitKernelCpp}: trap raised\n";
        var result = await RunDemanglerProcessAsync(objDir, syntheticLog);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Empty, result.Stderr);
        Assert.Contains(nonZeroUnitKernelCs, result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(nonZeroUnitKernelCpp, result.Stdout, StringComparison.Ordinal);
        if (headerSymbolCpp is not null && headerSymbolCs is not null)
        {
            Assert.Contains(headerSymbolCs, result.Stdout, StringComparison.Ordinal);
            Assert.DoesNotContain(headerSymbolCpp, result.Stdout, StringComparison.Ordinal);
        }
    }

    // The obj directory of this build, its unit count (B > 1) and the non-empty lines of its artifact manifest.
    private static (string ObjDir, int UnitCount, string[] ManifestLines) ReadSplitBuild()
    {
        var objDir = LocateActiveObjDirectory();
        var unitCount = ReadPartitionUnitCount(Path.Combine(objDir, PartitionFileName));
        Assert.True(unitCount > 1, $"Expected split CPU module (B > 1), found B = {unitCount}.");
        var manifestLines = File.ReadAllLines(Path.Combine(objDir, ManifestFileName))
            .Where(static line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
        return (objDir, unitCount, manifestLines);
    }

    // The symbol file of sourcePath, after checking that the source's line-1 hash matches its content.
    private static (string CsymText, string Hash) ReadVerifiedSymbolFile(string sourcePath)
    {
        var csymPath = sourcePath + ".csym.json";
        Assert.True(File.Exists(sourcePath), $"Missing generated source '{sourcePath}'.");
        Assert.True(File.Exists(csymPath), $"Missing symbol file '{csymPath}'.");
        Assert.True(
            CuriusNameEncoding.TryReadSymbolHeaderHash(ReadFirstLine(sourcePath), out var hash),
            $"Missing symbol header line in '{sourcePath}'.");
        Assert.Equal(CuriusNameEncoding.ComputeSourceHash(File.ReadAllText(sourcePath, Encoding.UTF8)), hash);
        return (File.ReadAllText(csymPath, Encoding.UTF8), hash);
    }

    private static IReadOnlyDictionary<string, string> ReadSymbols(string sourcePath)
    {
        var (csymText, hash) = ReadVerifiedSymbolFile(sourcePath);
        return CuriusNameEncoding.ParseSymbolFile(csymText, hash);
    }

    private static string LocateActiveObjDirectory()
    {
        var projectDir = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cpu");
        var relativeFromBin = Path.GetRelativePath(Path.Combine(projectDir, "bin"), AppContext.BaseDirectory);
        var candidate = Path.Combine(projectDir, "obj", relativeFromBin);
        if (File.Exists(Path.Combine(candidate, PartitionFileName)))
        {
            return candidate;
        }

        var objRoot = Path.Combine(projectDir, "obj");
        Assert.True(Directory.Exists(objRoot), $"Intermediate directory '{objRoot}' not found.");

        string? newestFile = null;
        var newestTime = DateTime.MinValue;
        foreach (var file in Directory.EnumerateFiles(objRoot, PartitionFileName, SearchOption.AllDirectories))
        {
            var writeTime = File.GetLastWriteTimeUtc(file);
            if (newestFile is null || writeTime > newestTime)
            {
                newestFile = file;
                newestTime = writeTime;
            }
        }

        var resolvedDir = newestFile is null ? null : Path.GetDirectoryName(newestFile);
        Assert.True(resolvedDir is not null && Directory.Exists(resolvedDir), $"'{PartitionFileName}' not found.");
        return resolvedDir;
    }

    private static string LocateGeneratorsAssembly()
    {
        var testsProjectDir = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cpu");
        var relativeFromBin = Path.GetRelativePath(Path.Combine(testsProjectDir, "bin"), AppContext.BaseDirectory);
        var genProjectDir = RepositoryPaths.Combine("src", "Compiler", "Kassyi.Curius.Compiler.Generators");
        var candidate = Path.Combine(
            genProjectDir,
            "bin",
            relativeFromBin,
            "Kassyi.Curius.Compiler.Generators.dll");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        var genBinRoot = Path.Combine(genProjectDir, "bin");
        Assert.True(Directory.Exists(genBinRoot), $"Generator binary directory '{genBinRoot}' not found.");

        string? newestDll = null;
        var newestTime = DateTime.MinValue;
        foreach (var file in Directory.EnumerateFiles(
            genBinRoot,
            "Kassyi.Curius.Compiler.Generators.dll",
            SearchOption.AllDirectories))
        {
            var writeTime = File.GetLastWriteTimeUtc(file);
            if (newestDll is null || writeTime > newestTime)
            {
                newestDll = file;
                newestTime = writeTime;
            }
        }

        Assert.True(
            newestDll is not null && File.Exists(newestDll),
            "Could not locate Kassyi.Curius.Compiler.Generators.dll.");
        return newestDll;
    }

    private static int ReadPartitionUnitCount(string partitionPath)
    {
        Assert.True(File.Exists(partitionPath), $"Partition file '{partitionPath}' not found.");
        using var stream = File.OpenRead(partitionPath);
        using var doc = JsonDocument.Parse(stream);
        Assert.Equal("Cpu", doc.RootElement.GetProperty("dialect").GetString());
        return doc.RootElement.GetProperty("B").GetInt32();
    }

    private static string ReadFirstLine(string path)
    {
        using var reader = File.OpenText(path);
        return reader.ReadLine() ?? string.Empty;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunDemanglerProcessAsync(
        string objDir,
        string standardInput)
    {
        var generatorsDll = LocateGeneratorsAssembly();
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = RepositoryPaths.Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(generatorsDll);
        startInfo.ArgumentList.Add("demangle");
        startInfo.ArgumentList.Add("-");
        startInfo.ArgumentList.Add(objDir);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to launch demangler process.");

        await using (var writer = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)))
        {
            await writer.WriteAsync(standardInput);
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(cts.Token);

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }
}
