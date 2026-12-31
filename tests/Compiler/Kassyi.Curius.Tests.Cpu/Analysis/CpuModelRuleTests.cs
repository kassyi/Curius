#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analysis;

// The rule that picks the CPU model of a kernel, one row for each combination of the attribute, the project switch,
// whether the state machine keeps the kernel and whether the stack forms run it
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class CpuModelRuleTests
{
    private const string StacksProperty = "build_property.CuriusNativeStacksAvailable";

    private static string Curi0003 => CuriusDiagnostics.UnsupportedSyntax.Id;

    private static string Curi0039 => CuriusDiagnostics.CrossBarrierRefStructProhibited.Id;

    private static string Curi0062 => CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id;

    private static string Curi0136 => CuriusDiagnostics.CpuStateMachineCannotKeepKernel.Id;

    private static string Curi0137 => CuriusDiagnostics.CpuStacksCannotRunKernel.Id;

    // attribute ("" for none), project switch of both paths ("" for none), kernel, model on each path, diagnostics
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("", "", "KeptRunsKernel", "StateMachine", "")]
    [InlineData("", "", "KeptCannotRunKernel", "StateMachine", "")]
    [InlineData("", "", "HeldRunsKernel", "Stack", "")]
    [InlineData("", "", "HeldCannotRunKernel", "Error", "CURI0039")]
    [InlineData("", "", "HeldInCalleeKernel", "Stack", "")]
    [InlineData("", "StateMachine", "KeptRunsKernel", "StateMachine", "")]
    [InlineData("", "StateMachine", "KeptCannotRunKernel", "StateMachine", "")]
    [InlineData("", "StateMachine", "HeldRunsKernel", "Error", "CURI0039")]
    [InlineData("", "StateMachine", "HeldCannotRunKernel", "Error", "CURI0039")]
    [InlineData("", "Stack", "KeptRunsKernel", "Stack", "")]
    [InlineData("", "Stack", "KeptCannotRunKernel", "StateMachine", "")]
    [InlineData("", "Stack", "HeldRunsKernel", "Stack", "")]
    [InlineData("", "Stack", "HeldCannotRunKernel", "StateMachine", "CURI0039")]
    [InlineData("Auto", "StateMachine", "HeldRunsKernel", "Error", "CURI0039")]
    [InlineData("Auto", "Stack", "KeptRunsKernel", "Stack", "")]
    [InlineData("StateMachine", "", "KeptRunsKernel", "StateMachine", "")]
    [InlineData("StateMachine", "", "KeptCannotRunKernel", "StateMachine", "")]
    [InlineData("StateMachine", "", "HeldRunsKernel", "Error", "CURI0039,CURI0136")]
    [InlineData("StateMachine", "", "HeldCannotRunKernel", "Error", "CURI0039,CURI0136")]
    [InlineData("StateMachine", "StateMachine", "KeptRunsKernel", "StateMachine", "")]
    [InlineData("StateMachine", "StateMachine", "KeptCannotRunKernel", "StateMachine", "")]
    [InlineData("StateMachine", "StateMachine", "HeldRunsKernel", "Error", "CURI0039,CURI0136")]
    [InlineData("StateMachine", "StateMachine", "HeldCannotRunKernel", "Error", "CURI0039,CURI0136")]
    [InlineData("StateMachine", "Stack", "KeptRunsKernel", "StateMachine", "")]
    [InlineData("StateMachine", "Stack", "KeptCannotRunKernel", "StateMachine", "")]
    [InlineData("StateMachine", "Stack", "HeldRunsKernel", "Error", "CURI0039,CURI0136")]
    [InlineData("StateMachine", "Stack", "HeldCannotRunKernel", "Error", "CURI0039,CURI0136")]
    [InlineData("Stack", "", "KeptRunsKernel", "Stack", "")]
    [InlineData("Stack", "", "KeptCannotRunKernel", "Error", "CURI0137")]
    [InlineData("Stack", "", "HeldRunsKernel", "Stack", "")]
    [InlineData("Stack", "", "HeldCannotRunKernel", "Error", "CURI0039,CURI0137")]
    [InlineData("Stack", "StateMachine", "KeptRunsKernel", "Stack", "")]
    [InlineData("Stack", "StateMachine", "KeptCannotRunKernel", "Error", "CURI0137")]
    [InlineData("Stack", "StateMachine", "HeldRunsKernel", "Stack", "")]
    [InlineData("Stack", "StateMachine", "HeldCannotRunKernel", "Error", "CURI0039,CURI0137")]
    [InlineData("Stack", "Stack", "KeptRunsKernel", "Stack", "")]
    [InlineData("Stack", "Stack", "KeptCannotRunKernel", "Error", "CURI0137")]
    [InlineData("Stack", "Stack", "HeldRunsKernel", "Stack", "")]
    [InlineData("Stack", "Stack", "HeldCannotRunKernel", "Error", "CURI0039,CURI0137")]
    [InlineData("", "", "NullableSwitchKernel", "Stack", "")]
    [InlineData("", "StateMachine", "NullableSwitchKernel", "Error", "CURI0062")]
    [InlineData("StateMachine", "", "NullableSwitchKernel", "Error", "CURI0062,CURI0136")]
    [InlineData("", "", "ShuffleInFixedKernel", "StateMachine", "CURI0062")]
    [InlineData("StateMachine", "", "ShuffleInFixedKernel", "StateMachine", "CURI0062")]
    [InlineData("", "", "CheckedBlockKernel", "StateMachine", "")]
    [InlineData("StateMachine", "", "CheckedBlockKernel", "StateMachine", "")]
    public async Task Decide_EachCellOfTheRule_GivesTheModelAndItsDiagnostics(
        string attribute,
        string project,
        string kernel,
        string expectedModel,
        string expectedDiagnostics)
    {
        var compilation = CompileCases(kernel, attribute);
        var models = Models(project, nativeStacks: true);

        foreach (var path in new[] { CpuPath.Native, CpuPath.Managed })
        {
            Assert.Equal(expectedModel, Decide(compilation, kernel, models, path, CpuAnalysisStage.Lowered).Model.ToString());
        }

        var reported = await ReportAsync(compilation, project, nativeStacks: true, kernel);
        Assert.Equal(expectedDiagnostics, string.Join(",", reported.Select(static d => d.Id).Distinct()));
    }

    // Without native stacks the native path keeps what the state machine keeps and reports the rest, whatever the
    // managed path does
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("", "KeptRunsKernel", "StateMachine", "StateMachine", "")]
    [InlineData("", "HeldRunsKernel", "Error", "Stack", "CURI0039")]
    [InlineData("Stack", "KeptRunsKernel", "Error", "Stack", "CURI0137")]
    [InlineData("Stack", "HeldRunsKernel", "Error", "Stack", "CURI0039,CURI0137")]
    public async Task Decide_BuildWithoutNativeStacks_KeepsTheNativePathOffTheStacks(
        string attribute,
        string kernel,
        string expectedNative,
        string expectedManaged,
        string expectedDiagnostics)
    {
        var compilation = CompileCases(kernel, attribute);
        var models = Models("", nativeStacks: false);

        Assert.Equal(expectedNative,
            Decide(compilation, kernel, models, CpuPath.Native, CpuAnalysisStage.Lowered).Model.ToString());
        Assert.Equal(expectedManaged,
            Decide(compilation, kernel, models, CpuPath.Managed, CpuAnalysisStage.Lowered).Model.ToString());

        var reported = await ReportAsync(compilation, "", nativeStacks: false, kernel);
        Assert.Equal(expectedDiagnostics, string.Join(",", reported.Select(static d => d.Id).Distinct()));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReboundRefLocalKernel")]
    [InlineData("NullableSwitchKernel")]
    public async Task Decide_FormThatOnlyTheLoweringShows_IsMovedByTheGeneratorAlone(string kernel)
    {
        var compilation = CompileCases(kernel, "");
        var models = Models("", nativeStacks: true);

        foreach (var path in new[] { CpuPath.Native, CpuPath.Managed })
        {
            Assert.Equal(CpuModel.StateMachine,
                Decide(compilation, kernel, models, path, CpuAnalysisStage.Source).Model);
            Assert.Equal(CpuModel.Stack,
                Decide(compilation, kernel, models, path, CpuAnalysisStage.Lowered).Model);
        }

        var run = await KernelDiagnostics.RunCompilationAsync(
            compilation, "Cpu", new Dictionary<string, string> { [StacksProperty] = "true" });
        Assert.DoesNotContain(run.Analyzer.Concat(run.Generator), d => IsAbout(d, kernel));
    }

    // The state machine keeps an array of the thread in its frame, so no path moves the kernel
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Decide_ArrayAcrossTheBarrier_StaysOnTheStateMachine()
    {
        const string Kernel = "ArrayAcrossBarrierKernel";
        var compilation = CompileCases(Kernel, "");
        var models = Models("", nativeStacks: true);

        foreach (var path in new[] { CpuPath.Native, CpuPath.Managed })
        {
            Assert.Equal(CpuModel.StateMachine,
                Decide(compilation, Kernel, models, path, CpuAnalysisStage.Lowered).Model);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Report_DeviceFunctionSharedWithAStateMachineKernel_NamesThatKernel()
    {
        var reported = await RunDeviceCasesAsync(CompileCases("HeldStep", ""));

        var held = Assert.Single(reported, d => d.Id == Curi0039);
        Assert.Contains("MachineStepKernel", held.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Report_DeviceFunctionReachedOnlyByStackKernels_ReportsNothing()
    {
        var compilation = CompileCases("MachineStepKernel", "Stack");

        var reported = await RunDeviceCasesAsync(compilation);

        Assert.DoesNotContain(reported, d => d.Id == Curi0039 || d.Id == Curi0136 || d.Id == Curi0137);
    }

    // The kernel on stacks calls the stack form of the device function, the other one the state machine form
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generate_DeviceFunctionSharedByBothModels_WritesBothForms()
    {
        const string Name = "__curius_fn_CpuModelRuleCases__SharedStepKernels__HeldStep";

        var (driver, _, _) = GeneratorTestRunner.RunGenerator(CompileCases("HeldStep", ""), "Cpu",
            new Dictionary<string, string> { [StacksProperty] = "true" });

        var deviceCode = driver.GetRunResult().GeneratedTrees
            .Single(static t => Path.GetFileName(t.FilePath) == "CuriusSharedCpuDeviceCode.g.cs")
            .GetText()
            .ToString();
        Assert.Contains($"inline bool {Name}(", deviceCode, StringComparison.Ordinal);
        Assert.Contains($"inline void {Name}(", deviceCode, StringComparison.Ordinal);
    }

    private static async Task<IReadOnlyList<Diagnostic>> RunDeviceCasesAsync(Compilation compilation)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(
            compilation, "Cpu", new Dictionary<string, string> { [StacksProperty] = "true" });
        return run.Analyzer.Concat(run.Generator)
            .Where(static d => IsAbout(d, "HeldStep"))
            .ToArray();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Decide_KernelWithoutManagedCopy_HasNoManagedStackForm()
    {
        var compilation = CompileCases("HeldFileLocalKernel", "");
        var models = Models("", nativeStacks: true);

        var native = Decide(compilation, "HeldFileLocalKernel", models, CpuPath.Native, CpuAnalysisStage.Lowered);
        var managed = Decide(compilation, "HeldFileLocalKernel", models, CpuPath.Managed, CpuAnalysisStage.Lowered);

        Assert.Equal(CpuModel.Stack, native.Model);
        Assert.Equal(CpuModel.Error, managed.Model);
        Assert.Equal("NoManagedCopy", managed.Reason?.Name);
    }

    // A managed launch that throws anyway is no reason to refuse the kernel
    // mutant: CpuModelChoice.cs:FindLauncherObstacle without Stopped
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("")]
    [InlineData("Stack")]
    public async Task Decide_KernelWhoseManagedLaunchThrows_RunsOnStacks(string attribute)
    {
        var compilation = CompileCases("HeldStoppedKernel", attribute);
        var models = Models("", nativeStacks: true);

        var native = Decide(compilation, "HeldStoppedKernel", models, CpuPath.Native, CpuAnalysisStage.Lowered);
        var managed = Decide(compilation, "HeldStoppedKernel", models, CpuPath.Managed, CpuAnalysisStage.Lowered);
        var reported = await ReportAsync(compilation, "", nativeStacks: true, "HeldStoppedKernel");

        Assert.Equal(CpuModel.Stack, native.Model);
        Assert.Equal(CpuModel.Stack, managed.Model);
        Assert.Empty(reported);
    }

    // The reason of the stack forms stays when the managed launch throws as well
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Report_StoppedKernelThatStacksCannotRun_StillSaysWhy()
    {
        var reported = await ReportAsync(
            CompileCases("StoppedCannotRunKernel", "Stack"), "", nativeStacks: true, "StoppedCannotRunKernel");

        var messages = reported.Where(d => d.Id == Curi0137)
            .Select(static d => d.GetMessage(CultureInfo.InvariantCulture))
            .ToArray();
        Assert.Contains(messages, static m => m.Contains("the native CPU path", StringComparison.Ordinal));
        Assert.Contains(messages, static m => m.Contains("the managed CPU path", StringComparison.Ordinal));
        Assert.All(messages, static m => Assert.Contains("struct member", m, StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Report_AttributeThatCannotBeKept_NamesTheKernelAndWhy()
    {
        var machine = await ReportAsync(
            CompileCases("HeldRunsKernel", "StateMachine"), "", nativeStacks: true, "HeldRunsKernel");
        var stack = await ReportAsync(
            CompileCases("KeptCannotRunKernel", "Stack"), "", nativeStacks: true, "KeptCannotRunKernel");

        var keep = Assert.Single(machine, d => d.Id == Curi0136).GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains("RuleKernels.HeldRunsKernel", keep, StringComparison.Ordinal);
        Assert.Contains("element", keep, StringComparison.Ordinal);
        Assert.Contains("struct member",
            stack.First(d => d.Id == Curi0137).GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Report_AutoKernelThatNeitherModelRuns_SaysWhyTheStacksCannot()
    {
        var reported = await ReportAsync(
            CompileCases("HeldCannotRunKernel", ""), "", nativeStacks: true, "HeldCannotRunKernel");

        var message = reported.First(d => d.Id == Curi0039).GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains("is CpuExecutionModel.Auto and cannot run on CPU stacks", message, StringComparison.Ordinal);
        Assert.Contains("struct member", message, StringComparison.Ordinal);
    }

    // The attribute of the one kernel under test is written over; the others keep theirs
    private static Compilation CompileCases(string kernel, string attribute)
    {
        var source = File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Analysis", "Cases", "CpuModelRuleCases.cs"));
        if (attribute.Length > 0)
        {
            var name = source.IndexOf($"void {kernel}(", StringComparison.Ordinal);
            var at = source.LastIndexOf("[GpuKernel", name, StringComparison.Ordinal);
            var end = source.IndexOf(']', at) + 1;
            source = string.Concat(
                source.AsSpan(0, at), $"[GpuKernel(CpuExecutionModel.{attribute})]", source.AsSpan(end));
        }

        return RoslynTestUtility.CreateCompilation(source);
    }

    private static CpuBarrierModels Models(string project, bool nativeStacks) => new(
        project switch
        {
            "Stack" => NativeBarrierModel.Stack,
            "StateMachine" => NativeBarrierModel.StateMachine,
            _ => NativeBarrierModel.Auto
        },
        project switch
        {
            "Stack" => ManagedBarrierModel.Stack,
            "StateMachine" => ManagedBarrierModel.StateMachine,
            _ => ManagedBarrierModel.Auto
        },
        BuildsCpuPaths: true)
    {
        NativeStacksAvailable = nativeStacks
    };

    private static CpuModelDecision Decide(
        Compilation compilation,
        string kernel,
        CpuBarrierModels models,
        CpuPath path,
        CpuAnalysisStage stage)
    {
        var tree = compilation.SyntaxTrees.Single(t => t.ToString().Contains("CpuModelRuleCases", StringComparison.Ordinal));
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == kernel);
        var symbol = model.GetDeclaredSymbol(declaration);
        Assert.NotNull(symbol);
        return CpuModelChoice.Decide(symbol, declaration, model, models, path, stage);
    }

    // What the analyzer and the generator report about the kernel and what it reaches, of the ids of the rule
    private static async Task<IReadOnlyList<Diagnostic>> ReportAsync(
        Compilation compilation,
        string project,
        bool nativeStacks,
        string kernel)
    {
        var options = new Dictionary<string, string> { [StacksProperty] = nativeStacks ? "true" : "false" };
        if (project.Length > 0)
        {
            options["build_property.CuriusNativeBarrierModel"] = project;
            options["build_property.CuriusManagedBarrierModel"] = project;
        }

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu", options);
        return run.Analyzer.Concat(run.Generator)
            .Where(d => (d.Id == Curi0003 || d.Id == Curi0039 || d.Id == Curi0062 || d.Id == Curi0136 ||
                         d.Id == Curi0137) &&
                        IsAbout(d, kernel))
            .OrderBy(static d => d.Id, StringComparer.Ordinal)
            .ToArray();
    }

    // Inside the declaration of the kernel, or naming it
    private static bool IsAbout(Diagnostic diagnostic, string kernel)
    {
        if (diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains(kernel, StringComparison.Ordinal))
        {
            return true;
        }

        return diagnostic.Location.SourceTree?.GetRoot().FindNode(diagnostic.Location.SourceSpan)
            .FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText == kernel;
    }
}
