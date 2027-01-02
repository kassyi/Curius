#nullable enable
using System.IO;
using Kassyi.Curius.Compiler.Aot;
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Cpu;
using Kassyi.Curius.Naming;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cpu.Generator;

/// <summary>
/// The generator decides per native module whether it runs on native stacks, and the prelude and the line on line 2 of
/// each unit (<c>NativeStacksLine</c>, which the build task reads) follow that one decision.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class NativeStacksLineTests
{
    private const string HashHeader = "// curius-symbols: ";
    private const string AssemblyName = "MegaTestCompilationBase";

    // The device function and the kernel that the module holds; one kernel is enough, the module is one unit
    private static readonly string s_source =
        RoslynTestUtility.ReadTestCase("Generator/NativeStacksLine_OneKernel.cu.cs");

    [Theory]
    [InlineData("// curius:native-stacks true", true, true)]
    [InlineData("// curius:native-stacks false", true, false)]
    [InlineData("// curius:native-stacks true\r", true, true)]
    [InlineData("// curius:native-stacks false\r", true, false)]
    [InlineData("// curius:native-stacks", false, false)]
    [InlineData("// curius:native-stacks ", false, false)]
    [InlineData("// curius:native-stacks True", false, false)]
    [InlineData("// curius:native-stacks truex", false, false)]
    [InlineData("// curius:native-stacks  true", false, false)]
    [InlineData("// curius:native-stacks true ", false, false)]
    [InlineData("//curius:native-stacks true", false, false)]
    [InlineData("// curius:native-stacks 1", false, false)]
    [InlineData("", false, false)]
    [InlineData("// curius-symbols: 0123456789abcdef", false, false)]
    [Scenario(TestScenario.Boundary)]
    public void TryParse_Line_AcceptsOnlyTheTwoExactForms(string line, bool isMark, bool runsOnNativeStacks)
    {
        var parsed = NativeStacksLine.TryParse(line.AsSpan(), out var value);

        Assert.Equal(isMark, parsed);
        Assert.Equal(runsOnNativeStacks, value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Scenario(TestScenario.HappyPath)]
    public void Format_Value_RoundTripsThroughTryParse(bool runsOnNativeStacks)
    {
        var line = NativeStacksLine.Format(runsOnNativeStacks);

        Assert.EndsWith("\n", line, StringComparison.Ordinal);
        Assert.True(NativeStacksLine.TryParse(line.AsSpan(0, line.Length - 1), out var value));
        Assert.Equal(runsOnNativeStacks, value);
    }

    // Today the module follows the project property; the per-kernel choice changes this one method
    [Theory]
    [InlineData("Cpu", true, true)]
    [InlineData("Cpu", false, false)]
    [InlineData("Cuda", true, false)]
    [InlineData("Cuda", false, false)]
    [Scenario(TestScenario.Boundary)]
    public void DecideRunsOnNativeStacks_Config_FollowsTheProjectProperty(
        string dialect, bool stackProperty, bool expected)
    {
        var config = new GeneratorConfig(dialect, EmitSource: false, IntermediateOutputPath: null)
        {
            NativeBarrierModel = stackProperty ? NativeBarrierModel.Stack : NativeBarrierModel.StateMachine
        };

        Assert.Equal(expected,
            NativeModuleAssembler.DecideRunsOnNativeStacks(in config, ImmutableArray<TranspiledKernelResult>.Empty));
    }

    // The prelude reads the value of the module, not the property of the project
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [Scenario(TestScenario.Boundary)]
    public void GetPreludeSource_ModuleValue_DecidesTheStackRuntime(bool stackProperty, bool runsOnNativeStacks)
    {
        var config = new GeneratorConfig("Cpu", EmitSource: false, IntermediateOutputPath: null)
        {
            NativeBarrierModel = stackProperty ? NativeBarrierModel.Stack : NativeBarrierModel.StateMachine
        };

        var prelude = NativeModuleAssembler.GetPreludeSource(in config, runsOnNativeStacks);

        Assert.Equal(runsOnNativeStacks,
            prelude.Contains(CuriusPreludeResources.CppStackThreads, StringComparison.Ordinal));
        Assert.StartsWith(CuriusPreludeResources.Cpp, prelude, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Stack", true)]
    [InlineData("StateMachine", false)]
    [InlineData("", false)]
    [Scenario(TestScenario.HappyPath)]
    public void CpuModule_Generated_CarriesTheLineOnLine2BelowTheHashHeader(string model, bool runsOnNativeStacks)
    {
        var module = GenerateCpuModule(model, emitSource: false, out _);

        var lines = LinesOf(module);
        Assert.StartsWith(HashHeader, lines[0], StringComparison.Ordinal);
        Assert.Equal(NativeStacksLine.Format(runsOnNativeStacks), lines[1] + "\n");
        Assert.Single(lines, static line => line.StartsWith(NativeStacksLine.Marker, StringComparison.Ordinal));
        Assert.Equal(runsOnNativeStacks,
            module.Contains(CuriusPreludeResources.CppStackThreads, StringComparison.Ordinal));
    }

    // Line 1 is the hash of everything below it, so the line decides the hash: flipping it alone changes the hash
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CpuModule_Generated_HashHeaderCoversTheLine()
    {
        var module = GenerateCpuModule("Stack", emitSource: false, out _);

        var lines = LinesOf(module);
        Assert.True(CuriusNameEncoding.TryReadSymbolHeaderHash(lines[0], out var headerHash));
        Assert.Equal(headerHash, CuriusNameEncoding.ComputeSourceHash(module));
        var below = string.Join("\n", lines.Skip(2));
        Assert.NotEqual(
            CuriusNameEncoding.ComputeSourceHash(NativeStacksLine.Format(true) + below),
            CuriusNameEncoding.ComputeSourceHash(NativeStacksLine.Format(false) + below));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaModule_Generated_CarriesNoLine()
    {
        var module = GenerateModule("Cuda", ".g.cu", new Dictionary<string, string>
        {
            ["build_property.CuriusNativeBarrierModel"] = "Stack"
        });

        Assert.DoesNotContain(NativeStacksLine.Marker, module, StringComparison.Ordinal);
    }

    // Both places that write the prelude read the same value: the AOT module and the CuriusEmitSource constant that
    // the JIT path compiles. The module holds the prelude of the constant as it is
    [Theory]
    [InlineData("Stack")]
    [InlineData("StateMachine")]
    [Scenario(TestScenario.HappyPath)]
    public void CpuModule_Generated_HoldsThePreludeOfTheEmitSourceConstant(string model)
    {
        var module = GenerateCpuModule(model, emitSource: true, out var emittedPrelude);

        Assert.NotNull(emittedPrelude);
        Assert.Contains(emittedPrelude, module, StringComparison.Ordinal);
        Assert.Equal(model == "Stack",
            emittedPrelude.Contains(CuriusPreludeResources.CppStackThreads, StringComparison.Ordinal));
        var lines = LinesOf(module);
        Assert.Equal(NativeStacksLine.Format(model == "Stack"), lines[1] + "\n");
    }

    // A kernel on native stacks makes the module run on them, and the state machine of the kernel beside it is written
    // as it is without that kernel on stacks
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CpuModule_OneKernelOnEachModel_RunsOnNativeStacksAndKeepsTheStateMachine()
    {
        var source = File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Generator", "Cases", "CpuModelMixedCases.cs"));
        const string StackAttribute = "[GpuKernel(CpuExecutionModel.Stack)]";
        var at = source.IndexOf(StackAttribute, StringComparison.Ordinal);
        var allMachine = string.Concat(source.AsSpan(0, at), "[GpuKernel]", source.AsSpan(at + StackAttribute.Length));

        var mixed = GenerateUnderAuto(source, out var mixedTrees);
        var machine = GenerateUnderAuto(allMachine, out var machineTrees);

        Assert.Equal(NativeStacksLine.Format(true), LinesOf(mixed)[1] + "\n");
        Assert.Contains(CuriusPreludeResources.CppStackThreads, mixed, StringComparison.Ordinal);
        Assert.Equal(NativeStacksLine.Format(false), LinesOf(machine)[1] + "\n");
        Assert.Equal(MachineKernelTrees(machineTrees), MachineKernelTrees(mixedTrees));
    }

    // The prelude is chosen from the device code of the module, and here only the kernel names the wait
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CpuModule_KernelOnlyStructThatWaits_DefinesTheWaitWithoutStacks()
    {
        var module = GenerateModule("Cpu", ".g.cpp", new Dictionary<string, string>
        {
            ["build_property.CuriusNativeBarrierModel"] = "StateMachine"
        }, out _, RoslynTestUtility.ReadTestCase("Generator/NativeStacksLine_KernelOnlyWaitingStruct.cu.cs"));

        Assert.Equal(NativeStacksLine.Format(false), LinesOf(module)[1] + "\n");
        Assert.Contains("__curius_stack_member_barrier();", module, StringComparison.Ordinal);
        Assert.Contains("inline void __curius_stack_member_barrier() {", module, StringComparison.Ordinal);
    }

    private static string GenerateUnderAuto(string source, out GeneratorDriverRunResult trees)
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var options = new Dictionary<string, string>
            {
                ["build_property.CuriusNativeStacksAvailable"] = "true",
                ["build_property.IntermediateOutputPath"] = ".",
                ["build_property.MSBuildProjectDirectory"] = directory
            };
            var (driver, _, diagnostics) = GeneratorTestRunner.RunGenerator(
                RoslynTestUtility.CreateCompilation(source), "Cpu", options);
            Assert.Empty(diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error));
            trees = driver.GetRunResult();
            return File.ReadAllText(Path.Combine(directory, $"Kassyi.Curius.Kernels_{AssemblyName}.g.cpp"));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static string MachineKernelTrees(GeneratorDriverRunResult result)
    {
        var trees = result.GeneratedTrees
            .Where(static t => Path.GetFileName(t.FilePath).Contains("MachineKernels", StringComparison.Ordinal))
            .OrderBy(static t => t.FilePath, StringComparer.Ordinal)
            .Select(static t => t.GetText().ToString())
            .ToArray();
        Assert.NotEmpty(trees);
        return string.Join("\n", trees);
    }

    private static List<string> LinesOf(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private static string GenerateCpuModule(string model, bool emitSource, out string? emittedPrelude)
    {
        var options = new Dictionary<string, string>();
        if (model.Length > 0)
        {
            options["build_property.CuriusNativeBarrierModel"] = model;
        }

        if (emitSource)
        {
            options["build_property.CuriusEmitSource"] = "true";
        }

        return GenerateModule("Cpu", ".g.cpp", options, out emittedPrelude);
    }

    private static string GenerateModule(string dialect, string extension, Dictionary<string, string> options) =>
        GenerateModule(dialect, extension, options, out _);

    private static string GenerateModule(
        string dialect, string extension, Dictionary<string, string> options, out string? emittedPrelude,
        string? source = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            options["build_property.IntermediateOutputPath"] = ".";
            options["build_property.MSBuildProjectDirectory"] = directory;
            var (driver, _, diagnostics) = GeneratorTestRunner.RunGenerator(
                RoslynTestUtility.CreateCompilation(source ?? s_source), dialect, options);
            var path = Path.Combine(directory, $"Kassyi.Curius.Kernels_{AssemblyName}{extension}");
            Assert.True(File.Exists(path),
                "The generator wrote " + string.Join(", ", Directory.GetFiles(directory)) + "; diagnostics: " +
                string.Join("; ", diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));

            emittedPrelude = null;
            foreach (var tree in driver.GetRunResult().GeneratedTrees)
            {
                if (Path.GetFileName(tree.FilePath) == $"CuriusShared{dialect}Prelude.g.cs")
                {
                    // The prelude is the value of the constant Source of the generated class
                    emittedPrelude = tree.GetRoot()
                        .DescendantNodes()
                        .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax>()
                        .Single(static d => d.Identifier.ValueText == "Source")
                        .Initializer?.Value is Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax literal
                        ? literal.Token.ValueText
                        : null;
                }
            }

            return File.ReadAllText(path);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
