#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Diagnostics;

// A device function that a state machine cannot keep is either reported or never run as a state machine, for every pair
// of project switches, also when the kernel that calls it falls back to the state machine on one path only
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class CpuModelFallbackDiagnosticsTests
{
    private const string Native = "build_property.CuriusNativeBarrierModel";
    private const string Managed = "build_property.CuriusManagedBarrierModel";

    private static readonly string[] s_switches = ["", "Stack", "StateMachine"];

    // Each holds one form across the barrier that only a stack keeps
    private static readonly Dictionary<string, string> s_heldForms = new(StringComparer.Ordinal)
    {
        ["Span"] = """
            Span<int> own = stackalloc int[4];
                    own[0] = t;
                    Gpu.SyncThreads();
                    return own[0];
            """,
        ["Pointer"] = """
            int x = t;
                    int* own = &x;
                    Gpu.SyncThreads();
                    return *own;
            """,
        ["ReboundRefLocal"] = """
            int x = t;
                    int y = t + 1;
                    ref int own = ref x;
                    own = ref y;
                    own += 1;
                    Gpu.SyncThreads();
                    return y;
            """
    };

    // Why a path cannot run the kernel on stacks: a cooperative kernel has no native stack form, a kernel with a ref
    // struct parameter no managed one
    private static readonly Dictionary<string, string> s_kernels = new(StringComparer.Ordinal)
    {
        ["None"] = "[GpuKernel] public static void Kernel(int[] data) => data[ThreadIndex.X] = Held(1);",
        ["Native"] = "[GpuKernel(Cooperative = true)] public static void Kernel(int[] data) => data[ThreadIndex.X] = Held(1);",
        ["Managed"] = "[GpuKernel] public static void Kernel(int[] data, View view) => data[ThreadIndex.X] = Held(view.A);"
    };

    public static TheoryData<string, string, string, string> Configurations()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var form in s_heldForms.Keys)
        {
            foreach (var obstacle in s_kernels.Keys)
            {
                foreach (var native in s_switches)
                {
                    foreach (var managed in s_switches)
                    {
                        data.Add(form, obstacle, native, managed);
                    }
                }
            }
        }

        return data;
    }

    public static TheoryData<string, string> Switches()
    {
        var data = new TheoryData<string, string>();
        foreach (var native in s_switches)
        {
            foreach (var managed in s_switches)
            {
                data.Add(native, managed);
            }
        }

        return data;
    }

    // The libraries that build without an error. For CUDA: each form without a kernel, with one that asks for no model
    // and with one that asks for the state machine. For the CPU: the forms that are not reported where no kernel reaches
    // them
    public static TheoryData<string, string, string> ScopeForms()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var form in s_scopeForms.Keys)
        {
            var isGrid = IsGrid(form);
            data.Add("Cuda", form, "");
            data.Add("Cuda", form, isGrid ? "[GpuKernel(Cooperative = true)]" : "[GpuKernel]");
            data.Add("Cuda", form, isGrid
                ? "[GpuKernel(CpuExecutionModel.StateMachine, Cooperative = true)]"
                : "[GpuKernel(CpuExecutionModel.StateMachine)]");
            if (isGrid || form == "LabeledUsing")
            {
                data.Add("Cpu", form, "");
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    [Scenario(TestScenario.SadPath)]
    public async Task HeldForm_CalleeOfAKernel_IsReportedOnceUnlessEveryPathRunsOnStacks(
        string form,
        string obstacle,
        string native,
        string managed)
    {
        var everyPathOnStacks = obstacle == "None" && native != "StateMachine" && managed != "StateMachine";

        var reported = await ReportInHeldAsync(Source(form, s_kernels[obstacle]), native, managed);

        Assert.Equal(everyPathOnStacks ? 0 : 1, reported.Length);
    }

    // The library runs the function on stacks for its own kernels and reports nothing, so another assembly must get no
    // state machine of it, nor one of the function that calls it
    [Theory]
    [MemberData(nameof(Switches))]
    [Scenario(TestScenario.Boundary)]
    public async Task ExportRecord_FunctionThatAStateMachineCannotKeep_IsStackOnlyUnlessReported(
        string native,
        string managed)
    {
        var source = Source("Span", "[GpuKernel(CpuExecutionModel.Stack)] public static void Kernel(int[] data) => data[ThreadIndex.X] = Held(1);");
        var library = DeviceLibraryBuilder.Build("ModelLib", Options(native, managed), source);

        Assert.Empty(await ReportInHeldAsync(source, native, managed));
        Assert.Equal((true, true, false),
            (IsStackOnly(library, "Held"), IsStackOnly(library, "CallsHeld"), IsStackOnly(library, "Kept")));
    }

    [Theory]
    [MemberData(nameof(Switches))]
    [Scenario(TestScenario.Boundary)]
    public async Task ExportRecord_FunctionThatNoKernelReaches_IsStackOnlyUnlessReported(
        string native,
        string managed)
    {
        var source = Source("Span", "");
        var library = DeviceLibraryBuilder.Build("ModelLib", Options(native, managed), source);

        var reported = (await ReportInHeldAsync(source, native, managed)).Length > 0;

        Assert.Equal(native == "StateMachine" || managed == "StateMachine", reported);
        Assert.Equal(!reported, IsStackOnly(library, "Held"));
    }

    // A library that reports no split point that the state machine leaves unsplit must not offer that state machine in
    // its record, whatever model a kernel of the library asks for: another assembly would run past the barrier in
    // silence. A CUDA build reports none, and a CPU build no SyncGrid in a function that no kernel reaches.
    // A consumer has no stacks for the warp collectives, which need no block barrier, nor for the cooperative kernel of
    // a SyncGrid, and reports the use (CURI0089). The scope of a using without a label is split, so its record offers the
    // state machine
    // mutant: asking the findings instead of the split points fails the fixed forms; not asking for the split points
    // fails LabeledUsing; asking only in a CUDA build fails SyncGrid for Cpu
    [Theory]
    [MemberData(nameof(ScopeForms))]
    [Scenario(TestScenario.SadPath)]
    public async Task ExportRecord_SplitPointInAScope_IsStackOnlyWhereTheStateMachineLeavesItUnsplit(
        string dialect,
        string form,
        string kernel)
    {
        var source = ScopeSource(s_scopeForms[form], kernel);
        var options = Options("", "");

        var library = DeviceLibraryBuilder.BuildForDialect("ModelLib", dialect, options, source);

        var build = await KernelDiagnostics.RunCompilationAsync(
            RoslynTestUtility.CreateCompilation(source), dialect, options);
        Assert.Empty(build.Analyzer.Concat(build.Generator).Where(static d => d.Severity == DiagnosticSeverity.Error));
        var isUnsplit = form == "LabeledUsing" || !form.Contains("Using", StringComparison.Ordinal);
        Assert.Equal((isUnsplit, isUnsplit, false),
            (IsStackOnly(library, "Held"), IsStackOnly(library, "CallsHeld"), IsStackOnly(library, "Kept")));

        var consumer = DeviceLibraryBuilder.CreateConsumer($$"""
            using Kassyi.Curius.Core;

            namespace ModelConsumer;

            public static partial class Kernels
            {
                [GpuKernel{{(IsGrid(form) ? "(Cooperative = true)" : "")}}]
                public static void Kernel(int[] data) =>
                    data[ThreadIndex.X] = ModelCases.Functions.Held(data, ThreadIndex.X);
            }
            """, library);
        var use = await KernelDiagnostics.RunCompilationAsync(consumer, "Cpu", options);
        Assert.Equal(isUnsplit && form != "LabeledUsing" ? [CuriusDiagnostics.DeviceExportUnusable.Id] : [],
            use.Analyzer.Concat(use.Generator)
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Select(static d => d.Id));
    }

    // CallsHeld is reached by no kernel; its state machine would call the one of Held, which is left out
    [Theory]
    [MemberData(nameof(Switches))]
    [Scenario(TestScenario.Boundary)]
    public void Generate_CallerOfAFunctionWithoutAStateMachine_HasNoneEither(string native, string managed)
    {
        var source = Source("Span", "[GpuKernel(CpuExecutionModel.Stack)] public static void Kernel(int[] data) => data[ThreadIndex.X] = Held(1);");

        var deviceCode = GenerateDeviceCode(RoslynTestUtility.CreateCompilation(source), native, managed);

        Assert.Contains("inline int __curius_fn_ModelCases__Functions__Held(", deviceCode, StringComparison.Ordinal);
        Assert.Contains("__curius_frame_ModelCases__Functions__Kept", deviceCode, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_frame_ModelCases__Functions__Held", deviceCode, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_frame_ModelCases__Functions__CallsHeld", deviceCode, StringComparison.Ordinal);
    }

    // The managed state machine of an unsafe function takes its frame by pointer, which a caller that is not unsafe
    // cannot pass (CS1503). Neither function is run as a state machine, so neither has one
    // mutant: writing the managed state machine whatever the model fails with CS1503
    [Theory]
    [InlineData("Cpu", "", "")]
    [InlineData("Cpu", "Stack", "")]
    [InlineData("Cpu", "", "Stack")]
    [InlineData("Cpu", "Stack", "Stack")]
    [InlineData("Cuda", "", "")]
    [Scenario(TestScenario.Boundary)]
    public void Generate_SafeCallerOfAnUnsafeFunctionOnStacks_CompilesWithoutAManagedStateMachine(
        string dialect,
        string native,
        string managed)
    {
        var compilation = RoslynTestUtility.CreateCompilation("""
            using Kassyi.Curius.Core;

            namespace ModelCases;

            public static partial class Functions
            {
                [GpuDeviceFunction]
                public static unsafe int Held(int t)
                {
                    int x = t;
                    int* own = &x;
                    Gpu.SyncThreads();
                    *own += 1;
                    return x;
                }

                [GpuDeviceFunction]
                public static int CallsHeld(int t)
                {
                    int held = Held(t);
                    Gpu.SyncThreads();
                    return held;
                }

                [GpuDeviceFunction]
                public static int Kept(int t)
                {
                    Gpu.SyncThreads();
                    return t;
                }

                [GpuKernel]
                public static void Kernel(int[] data) => data[ThreadIndex.X] = CallsHeld(1) + Kept(2);
            }
            """);

        var (driver, output, _) = GeneratorTestRunner.RunGenerator(compilation, dialect, Options(native, managed));

        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var managedCode = string.Concat(driver.GetRunResult().GeneratedTrees
            .Where(static t => t.FilePath.EndsWith("DeviceStateMachines.g.cs", StringComparison.Ordinal))
            .Select(static t => t.GetText().ToString()));
        Assert.Contains("__curius_statemachine_ModelCases__Functions__Kept", managedCode, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_statemachine_ModelCases__Functions__Held", managedCode,
            StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_statemachine_ModelCases__Functions__CallsHeld", managedCode,
            StringComparison.Ordinal);
    }

    // The library function has a stack form only, so a state machine of its caller would name a frame that no text defines
    [Theory]
    [InlineData("", "")]
    [InlineData("Stack", "")]
    [InlineData("", "Stack")]
    [InlineData("Stack", "Stack")]
    [Scenario(TestScenario.Boundary)]
    public void Generate_CallerOfAStackOnlyImport_HasNoStateMachine(string native, string managed)
    {
        var library = DeviceLibraryBuilder.Build("ModelLib", Options("", ""), Source("Span", ""));
        var consumer = DeviceLibraryBuilder.CreateConsumer("""
            using Kassyi.Curius.Core;

            namespace ModelConsumer;

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static int Own(int t) => ModelCases.Functions.CallsHeld(t) + 1;

                [GpuKernel]
                public static void Kernel(int[] data) => data[ThreadIndex.X] = Own(1);
            }
            """, library);

        var deviceCode = GenerateDeviceCode(consumer, native, managed);

        Assert.Contains("inline int __curius_fn_ModelConsumer__Kernels__Own(", deviceCode, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_frame_ModelConsumer__Kernels__Own", deviceCode, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_frame_ModelCases__Functions__", deviceCode, StringComparison.Ordinal);
    }

    // CURI0062 at a device function: the attribute keeps its kernel on stacks whatever the switches are, while a kernel
    // under a Stack switch may still fall back; without a kernel (null), one of another assembly may
    [Theory]
    [InlineData("(CpuExecutionModel.Stack)", "", "", 0)]
    [InlineData("(CpuExecutionModel.Stack)", "Stack", "", 0)]
    [InlineData("(CpuExecutionModel.Stack)", "", "Stack", 0)]
    [InlineData("(CpuExecutionModel.Stack)", "Stack", "Stack", 0)]
    [InlineData("(CpuExecutionModel.Stack)", "StateMachine", "StateMachine", 0)]
    [InlineData("", "", "", 0)]
    [InlineData("", "Stack", "Stack", 1)]
    [InlineData("", "Stack", "", 1)]
    [InlineData("", "StateMachine", "", 1)]
    [InlineData(null, "", "", 0)]
    [InlineData(null, "Stack", "Stack", 1)]
    [Scenario(TestScenario.Boundary)]
    public async Task SplitAfterARefReturn_CalleeOfAKernel_IsReportedUnlessTheKernelStaysOnStacks(
        string? attribute,
        string native,
        string managed,
        int expected)
    {
        var kernel = attribute is null
            ? ""
            : $"[GpuKernel{attribute}] public static void Kernel(int[] data) => Step(data);";
        var compilation = RoslynTestUtility.CreateCompilation($$"""
            using Kassyi.Curius.Core;

            namespace ModelCases;

            public static partial class Functions
            {
                [GpuDeviceFunction]
                public static ref int Slot(int[] data, int i) => ref data[i];

                [GpuDeviceFunction]
                public static int Wait(int x)
                {
                    Gpu.SyncThreads();
                    return x;
                }

                [GpuDeviceFunction]
                public static void Step(int[] data)
                {
                    Slot(data, ThreadIndex.X) = Wait(3);
                }

                {{kernel}}
            }
            """);

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu", Options(native, managed));

        Assert.Equal(expected, run.Analyzer.Concat(run.Generator)
            .Count(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id));
    }

    private static string GenerateDeviceCode(Compilation compilation, string native, string managed)
    {
        var (driver, _, _) = GeneratorTestRunner.RunGenerator(compilation, "Cpu", Options(native, managed));
        return driver.GetRunResult().GeneratedTrees
            .Single(static t => Path.GetFileName(t.FilePath) == "CuriusSharedCpuDeviceCode.g.cs")
            .GetText()
            .ToString();
    }

    private static string Source(string form, string kernel) => $$"""
        using System;
        using Kassyi.Curius.Core;

        namespace ModelCases;

        public ref struct View
        {
            public int A;
        }

        public static unsafe partial class Functions
        {
            [GpuDeviceFunction]
            public static int Held(int t)
            {
                {{s_heldForms[form]}}
            }

            [GpuDeviceFunction]
            public static int CallsHeld(int t)
            {
                int held = Held(t);
                Gpu.SyncThreads();
                return held;
            }

            [GpuDeviceFunction]
            public static int Kept(int t)
            {
                Gpu.SyncThreads();
                return t;
            }

            {{kernel}}
        }
        """;

    // The body of Held for each split point in the scope of a fixed statement, which the state machine leaves unsplit,
    // or of a using, which it splits unless the declaration has a label
    private static readonly Dictionary<string, string> s_scopeForms = new()
    {
        ["ShuffleInFixed"] = "fixed (int* p = data) { p[t] = t + 5; return Warp.ShuffleXorSync(0xFFFFFFFFu, p[t], 1); }",
        ["ShuffleInUsing"] =
            "using var guard = new Guard { V = t }; return Warp.ShuffleXorSync(0xFFFFFFFFu, guard.V + 5, 1);",
        ["MaskInUsing"] = "using var guard = new Guard { V = t }; return (int)Warp.ActiveMask() + guard.V;",
        ["GridInUsing"] = "using var guard = new Guard { V = t }; Gpu.SyncGrid(); return guard.V;",
        ["GridInUsingStatement"] = "using (var guard = new Guard { V = t }) { Gpu.SyncGrid(); return guard.V; }",
        ["GridInFixed"] = "fixed (int* p = data) { p[t] = t + 5; Gpu.SyncGrid(); return p[t]; }",
        ["LabeledUsing"] =
            "data[t] = t + 5; labeled: using var guard = new Guard { V = t }; Gpu.SyncThreads(); return data[t ^ 1];"
    };

    private static bool IsGrid(string form) => form.StartsWith("Grid", StringComparison.Ordinal);

    private static string ScopeSource(string held, string attribute) => $$"""
        using System;
        using Kassyi.Curius.Core;

        namespace ModelCases;

        public struct Guard : IDisposable
        {
            public int V;

            public void Dispose() => V = 0;
        }

        public static partial class Functions
        {
            [GpuDeviceFunction]
            public static unsafe int Held(int[] data, int t) { {{held}} }

            [GpuDeviceFunction]
            public static int CallsHeld(int[] data, int t) => Held(data, t) + 1;

            [GpuDeviceFunction]
            public static int Kept(int t)
            {
                Gpu.SyncThreads();
                return t;
            }

            {{(attribute.Length == 0
                ? ""
                : attribute + " public static void Kernel(int[] data) => data[ThreadIndex.X] = Held(data, ThreadIndex.X);")}}
        }
        """;

    private static Dictionary<string, string> Options(string native, string managed)
    {
        var options = new Dictionary<string, string> { ["build_property.CuriusNativeStacksAvailable"] = "true" };
        if (native.Length > 0)
        {
            options[Native] = native;
        }

        if (managed.Length > 0)
        {
            options[Managed] = managed;
        }

        return options;
    }

    // The errors inside Held, from the analyzer and the generator
    private static async Task<Diagnostic[]> ReportInHeldAsync(string source, string native, string managed)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(
            RoslynTestUtility.CreateCompilation(source), "Cpu", Options(native, managed));
        return run.Analyzer.Concat(run.Generator)
            .Where(static d => d.Severity == DiagnosticSeverity.Error &&
                d.Location.SourceTree?.GetRoot().FindNode(d.Location.SourceSpan)
                    .FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText == "Held")
            .ToArray();
    }

    private static bool IsStackOnly(MetadataReference library, string function)
    {
        var compilation = DeviceLibraryBuilder.CreateConsumer("public static class Consumer;", library);
        var assembly = Assert.IsAssignableFrom<IAssemblySymbol>(compilation.GetAssemblyOrModuleSymbol(library));
        var record = assembly.GetAttributes().Single(a =>
            a.AttributeClass?.Name == "GpuDeviceExportAttribute" &&
            a.ConstructorArguments.Any(argument =>
                argument.Value is string id && id.Contains($".Functions.{function}(", StringComparison.Ordinal)));
        return record.NamedArguments.Any(static a => a is { Key: "StackOnly", Value.Value: true });
    }
}
