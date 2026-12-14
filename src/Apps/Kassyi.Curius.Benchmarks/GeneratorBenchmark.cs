extern alias CuriusCompiler;

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using CuriusCompiler::Kassyi.Curius.Compiler;
using CuriusCompiler::Kassyi.Curius.Compiler.Backends.Cpp;
using CuriusCompiler::Kassyi.Curius.Compiler.Diagnostics.Kernel;
using CuriusCompiler::Kassyi.Curius.Compiler.Dialects;
using CuriusCompiler::Kassyi.Curius.Compiler.Ir.Bodies;
using CuriusCompiler::Kassyi.Curius.Compiler.Ir.Building;
using CuriusCompiler::Kassyi.Curius.Compiler.Ir.Classifying;
using CuriusCompiler::Kassyi.Curius.Compiler.Lowering;
using CuriusCompiler::Kassyi.Curius.Compiler.Marshaling;
using CuriusCompiler::Kassyi.Curius.Compiler.Transpiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Kassyi.Curius.Benchmarks;

/// <summary>
/// In-process CPU benchmarks measuring the Curius source generator (<see cref="GpuKernelGenerator"/>) and kernel analyzers
/// (<see cref="GpuKernelAnalyzer"/>, <see cref="KernelClassAnalyzer"/>, <see cref="KernelDeclarationAnalyzer"/>,
/// <see cref="BarrierUsageAnalyzer"/>, <see cref="ParallelDependentCallAnalyzer"/>) on the fixed benchmark kernel
/// suite in <c>GeneratorInputs</c>, and the build of the compiler's intermediate representation
/// (<see cref="IrBuilder"/>) of every GPU method of the suite.
/// </summary>
/// <remarks>
/// <para>
/// Runs entirely on the CPU without a GPU or disk I/O (<c>CuriusExportDeviceCode=false</c>, no
/// <c>IntermediateOutputPath</c>). Each generator iteration creates a fresh <see cref="CSharpGeneratorDriver"/> so that
/// Roslyn's incremental caching does not turn subsequent iterations into no-ops.
/// </para>
/// <para>
/// <see cref="Setup"/> runs the generator once per dialect and fails when it reports an error or leaves out a source it
/// should produce, so that a generator that stops early on the input is never measured as a speed-up.
/// </para>
/// </remarks>
[Config(typeof(CpuBenchmarkConfig))]
[MemoryDiagnoser]
public class GeneratorBenchmark
{
    // The wrapper hint name of an input class is its namespace and name joined by "__" (GlobalCppNames.GetHintName)
    private const string InputHintNamePrefix = "Kassyi__Curius__Tests__Shared__Differential__";

    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview);

    // The kernel classes of the inputs; each file holds the class of the same name
    private static readonly string[] s_benchmarkKernelClasses =
    [
        "BarrierAndWarpDifferentialKernels",
        "MathDifferentialKernels",
        "StructDifferentialKernels"
    ];

    private static readonly ImmutableArray<DiagnosticAnalyzer> s_kernelAnalyzers =
    [
        new GpuKernelAnalyzer(),
        new KernelClassAnalyzer(),
        new KernelDeclarationAnalyzer(),
        new BarrierUsageAnalyzer(),
        new ParallelDependentCallAnalyzer()
    ];

    private Prepared? _prepared;

    private Prepared State => _prepared ?? throw new InvalidOperationException("Benchmark is not initialized.");

    [GlobalSetup]
    public void Setup()
    {
        var compilation = CreateInputCompilation(ParseInputTrees());
        var cuda = new BenchmarkAnalyzerConfigOptionsProvider("Cuda");
        var cpu = new BenchmarkAnalyzerConfigOptionsProvider("Cpu");
        var analyzerOptions = new CompilationWithAnalyzersOptions(
            options: new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, cuda),
            onAnalyzerException: null,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: false);

        VerifyGeneratorRun(compilation, cuda, "Cuda");
        VerifyGeneratorRun(compilation, cpu, "Cpu");

        _prepared = new Prepared(compilation, cuda, cpu, analyzerOptions, FindGpuMethods(compilation),
            FindPlainDeviceFunctions(compilation));
        WarmUp();
    }

    // The global usings and one tree per benchmark kernel class, read from GeneratorInputs
    private static List<SyntaxTree> ParseInputTrees()
    {
        var repoRoot = FindRepositoryRoot();
        var inputsDir = Path.Combine(repoRoot, "src", "Apps", "Kassyi.Curius.Benchmarks", "GeneratorInputs");
        if (!Directory.Exists(inputsDir))
        {
            throw new DirectoryNotFoundException($"Benchmark kernel input directory not found: {inputsDir}");
        }

        var trees = new List<SyntaxTree>(s_benchmarkKernelClasses.Length + 1)
        {
            CSharpSyntaxTree.ParseText(
                """
                global using System;
                global using System.Collections.Generic;
                global using System.Runtime.CompilerServices;
                global using System.Runtime.InteropServices;
                global using Kassyi.Curius.Core;
                """,
                s_parseOptions,
                path: "__GlobalUsings.g.cs")
        };

        foreach (var className in s_benchmarkKernelClasses)
        {
            // The inputs end in .txt so that no project compiles them; the tree gets the .cu.cs name of a kernel file
            var treePath = Path.Combine(inputsDir, className + ".cu.cs");
            var file = treePath + ".txt";
            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"Benchmark kernel file not found: {file}");
            }

            trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), s_parseOptions, path: treePath));
        }

        return trees;
    }

    private static CSharpCompilation CreateInputCompilation(List<SyntaxTree> trees)
    {
        var compilation = CSharpCompilation.Create("GeneratorBenchmarkCompilation")
            .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithAllowUnsafe(true))
            .AddReferences(CollectMetadataReferences())
            .AddSyntaxTrees(trees);

        // Warm up the base compilation's symbol table and verify that the input kernels have no C# syntax/type errors
        // (excluding CS8795 for partial launch methods generated by GpuKernelGenerator).
        foreach (var diagnostic in compilation.GetDiagnostics())
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id != "CS8795")
            {
                throw new InvalidOperationException($"Benchmark input compilation has C# error: {diagnostic}");
            }
        }

        return compilation;
    }

    // Pre-warm Roslyn symbol tables and Tier-1 JIT compilation so in-process benchmarks measure steady-state execution.
    private void WarmUp()
    {
        for (var i = 0; i < 6; i++)
        {
            _ = RunGenerator_Cuda();
            _ = RunGenerator_Cpu();
            _ = RunAnalyzers();
            _ = BuildIr_Warm();
            _ = IrBodyLowering_Warm();
        }
    }

    [Benchmark]
    public int RunGenerator_Cuda() => RunGenerator(State.Cuda);

    [Benchmark]
    public int RunGenerator_Cpu() => RunGenerator(State.Cpu);

    /// <summary>
    /// <see cref="RunGenerator_Cpu"/> with the split pass of the IR left out of the lowering, so that the syntax passes
    /// alone hoist the split points: the cost the split pass adds to a CPU generator run.
    /// </summary>
    [Benchmark]
    public int RunGeneratorCpuWithoutIrSplitLowering()
    {
        using (AstLoweringPipeline.WithoutIrSplitLowering())
        {
            return RunGenerator(State.Cpu);
        }
    }

    [Benchmark]
    public int RunAnalyzers()
    {
        var state = State;
        var compilationWithAnalyzers = new CompilationWithAnalyzers(state.Compilation, s_kernelAnalyzers,
            state.AnalyzerOptions);
        var diagnostics = compilationWithAnalyzers.GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        return diagnostics.Length;
    }

    /// <summary>
    /// Builds the IR of every GPU method of the suite on the compilation the generator already bound, so that the
    /// operations come from the shared semantic models: the cost the IR adds to a generator run.
    /// </summary>
    [Benchmark]
    public int BuildIr_Warm() => BuildIr(State.Compilation, State.GpuMethods);

    /// <summary>
    /// Builds the IR of every GPU method of the suite on a new compilation of the same trees, so that the build binds
    /// the bodies itself: the upper bound of the cost.
    /// </summary>
    [Benchmark]
    public int BuildIr_Cold()
    {
        var compilation = CSharpCompilation.Create("GeneratorBenchmarkIrCompilation", State.Compilation.SyntaxTrees,
            State.Compilation.References, State.Compilation.Options);
        return BuildIr(compilation, FindGpuMethods(compilation));
    }

    /// <summary>
    /// Builds and classifies the IR of every GPU method of the suite on the compilation the generator already bound:
    /// the build plus the decision of each call's split and effect.
    /// </summary>
    [Benchmark]
    public int BuildAndClassifyIr_Warm()
    {
        var compilation = State.Compilation;
        var classified = 0;
        foreach (var method in State.GpuMethods)
        {
            if (IrBuilder.TryBuild(method, compilation, CancellationToken.None) is { } built)
            {
                _ = IrClassifier.Classify(built, compilation);
                classified++;
            }
        }

        return classified;
    }

    /// <summary>
    /// Lowers every plain device function of the suite through the C++ IR body pipeline (<see cref="IrBodyFronts"/>
    /// and <see cref="IrBodyLowering"/>) for <see cref="StandardCppDialect"/> on the compilation the generator already
    /// bound: the cost the IR route adds per device function.
    /// </summary>
    [Benchmark]
    public int IrBodyLowering_Warm() => LowerDeviceFunctions();

    /// <summary>
    /// <see cref="IrBodyLowering_Warm"/> with an observer that sums the time of each stage, printed after the run.
    /// </summary>
    [Benchmark]
    public int IrBodyLowering_Stages_Warm()
    {
        var observer = new StageTotals();
        int eligible;
        using (IrBodyProbe.Observe(observer))
        {
            eligible = LowerDeviceFunctions();
        }

        Console.WriteLine(observer.Describe());
        return eligible;
    }

    private int LowerDeviceFunctions()
    {
        var compilation = State.Compilation;
        var profile = CppBodyProfile.For(new StandardCppDialect());
        var eligible = 0;
        foreach (var method in State.PlainDeviceFunctions)
        {
            var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
            var result = IrBodyLowering.TryLower(front, profile, CancellationToken.None);
            if (result.Body is not null)
            {
                eligible++;
            }
        }

        return eligible;
    }

    private static int BuildIr(Compilation compilation, ImmutableArray<IMethodSymbol> methods)
    {
        var built = 0;
        foreach (var method in methods)
        {
            if (IrBuilder.TryBuild(method, compilation, CancellationToken.None) is not null)
            {
                built++;
            }
        }

        return built;
    }

    // The [GpuKernel] and [GpuDeviceFunction] methods declared in the trees, found by their attribute names
    private static ImmutableArray<IMethodSymbol> FindGpuMethods(Compilation compilation)
    {
        var methods = ImmutableArray.CreateBuilder<IMethodSymbol>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (node is MethodDeclarationSyntax method &&
                    (IsKernel(method) || HasAttribute(method, "GpuDeviceFunction")) &&
                    model.GetDeclaredSymbol(method) is { } symbol)
                {
                    methods.Add(symbol);
                }
            }
        }

        return methods.ToImmutable();
    }

    // The device functions the emission plan writes without a state machine, as the plain C++ route takes them
    private static ImmutableArray<IMethodSymbol> FindPlainDeviceFunctions(Compilation compilation)
    {
        var methods = ImmutableArray.CreateBuilder<IMethodSymbol>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (node is MethodDeclarationSyntax method && !IsKernel(method) &&
                    HasAttribute(method, "GpuDeviceFunction") &&
                    (method.Body is not null || method.ExpressionBody is not null) &&
                    MethodEmissionPlan.Create(method, model, isKernel: false) is
                    {
                        Kind: MethodEmissionKind.DeviceFunction, IsGpuKernelEntry: false, Symbol: { } symbol
                    })
                {
                    methods.Add(symbol);
                }
            }
        }

        return methods.ToImmutable();
    }

    private int RunGenerator(AnalyzerConfigOptionsProvider options)
    {
        var result = Generate(State.Compilation, options);
        return result.GeneratedTrees.Length + result.Diagnostics.Length;
    }

    private static GeneratorDriverRunResult Generate(CSharpCompilation compilation,
        AnalyzerConfigOptionsProvider options)
    {
        var generator = new GpuKernelGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: null,
            parseOptions: s_parseOptions,
            optionsProvider: options);

        return driver.RunGenerators(compilation).GetRunResult();
    }

    // Fails when the generator reports an error or leaves out the wrapper or the AOT source of an input class
    private static void VerifyGeneratorRun(CSharpCompilation compilation, AnalyzerConfigOptionsProvider options,
        string dialect)
    {
        var result = Generate(compilation, options);
        var run = result.Results[0];
        if (run.Exception is not null)
        {
            throw new InvalidOperationException($"The {dialect} generator run threw.", run.Exception);
        }

        foreach (var diagnostic in result.Diagnostics)
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                throw new InvalidOperationException($"The {dialect} generator run reported an error: {diagnostic}");
            }
        }

        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var source in run.GeneratedSources)
        {
            sources[source.HintName] = source.SourceText.ToString();
        }

        // The prelude and the device code that every kernel shares; on CUDA also the module context that loads them
        RequireSource(sources, $"CuriusShared{dialect}Prelude.g.cs", dialect);
        RequireSource(sources, $"CuriusShared{dialect}DeviceCode.g.cs", dialect);
        if (dialect == "Cuda")
        {
            var contextName = AotModuleNames.GetModuleContextName(AotModuleNames.GetModuleName(compilation));
            RequireSource(sources, $"{contextName}.g.cs", dialect);
        }

        RequireKernelSources(compilation, sources, dialect);
    }

    // The wrapper of each input class holds the C++ source of each of its kernels (the text of the AOT artifact)
    private static void RequireKernelSources(CSharpCompilation compilation, Dictionary<string, string> sources,
        string dialect)
    {
        var classesWithKernels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tree in compilation.SyntaxTrees)
        {
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (node is not MethodDeclarationSyntax { Parent: ClassDeclarationSyntax kernelClass } method ||
                    !IsKernel(method))
                {
                    continue;
                }

                var className = kernelClass.Identifier.ValueText;
                var kernelName = method.Identifier.ValueText;
                var wrapper = RequireSource(sources, InputHintNamePrefix + className + ".g.cs", dialect);
                var sourceConstant = $"public const string {kernelName}_Source = @\"";
                var at = wrapper.IndexOf(sourceConstant, StringComparison.Ordinal);
                if (at < 0 || wrapper.AsSpan(at + sourceConstant.Length).StartsWith("\";", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"The {dialect} generator run produced no C++ source for {className}.{kernelName}.");
                }

                classesWithKernels.Add(className);
            }
        }

        foreach (var className in s_benchmarkKernelClasses)
        {
            if (!classesWithKernels.Contains(className))
            {
                throw new InvalidOperationException(
                    $"The benchmark input class {className} has no [GpuKernel] method.");
            }
        }
    }

    private static string RequireSource(Dictionary<string, string> sources, string hintName, string dialect) =>
        sources.TryGetValue(hintName, out var text)
            ? text
            : throw new InvalidOperationException(
                $"The {dialect} generator run did not produce {hintName}. Produced: {string.Join(", ", sources.Keys)}");

    private static bool IsKernel(MethodDeclarationSyntax method) => HasAttribute(method, "GpuKernel");

    private static bool HasAttribute(MethodDeclarationSyntax method, string name)
    {
        foreach (var list in method.AttributeLists)
        {
            foreach (var attribute in list.Attributes)
            {
                if (attribute.Name is IdentifierNameSyntax { Identifier.ValueText: var text } &&
                    (text == name || text == name + "Attribute"))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in (ReadOnlySpan<string>)[AppContext.BaseDirectory, Directory.GetCurrentDirectory()])
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Curius.slnx")))
                {
                    return dir.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate repository root (Curius.slnx).");
    }

    private static List<MetadataReference> CollectMetadataReferences()
    {
        var runtimeDir = RuntimeEnvironment.GetRuntimeDirectory();
        var trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "";
        var references = new List<MetadataReference>(64);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var range in trustedAssemblies.AsSpan().Split(Path.PathSeparator))
        {
            var path = trustedAssemblies[range];
            if (string.IsNullOrWhiteSpace(path) ||
                !path.StartsWith(runtimeDir, StringComparison.OrdinalIgnoreCase) ||
                !seen.Add(path))
            {
                continue;
            }

            references.Add(MetadataReference.CreateFromFile(path));
        }

        AddAssemblyIfMissing(typeof(Gpu).Assembly.Location, references, seen);

        return references;
    }

    private static void AddAssemblyIfMissing(
        string location,
        List<MetadataReference> references,
        HashSet<string> seen)
    {
        if (!string.IsNullOrWhiteSpace(location) && File.Exists(location) && seen.Add(location))
        {
            references.Add(MetadataReference.CreateFromImage(File.ReadAllBytes(location)));
        }
    }

    private sealed record Prepared(
        CSharpCompilation Compilation,
        AnalyzerConfigOptionsProvider Cuda,
        AnalyzerConfigOptionsProvider Cpu,
        CompilationWithAnalyzersOptions AnalyzerOptions,
        ImmutableArray<IMethodSymbol> GpuMethods,
        ImmutableArray<IMethodSymbol> PlainDeviceFunctions);

    // The time of each stage of the IR body pipeline, summed over a run
    private sealed class StageTotals : IrBodyObserver
    {
        private readonly long[] _ticks = new long[Enum.GetValues<IrBodyStage>().Length];

        public override void OnStage(IrBodyStage stage, long ticks) => _ticks[(int)stage] += ticks;

        public string Describe()
        {
            var parts = new string[_ticks.Length];
            foreach (var stage in Enum.GetValues<IrBodyStage>())
            {
                var milliseconds = _ticks[(int)stage] * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                parts[(int)stage] = $"{stage} {milliseconds:F3} ms";
            }

            return "IR route stages: " + string.Join(", ", parts);
        }
    }

    private sealed class BenchmarkAnalyzerConfigOptionsProvider(string targetDialect) : AnalyzerConfigOptionsProvider
    {
        private readonly BenchmarkAnalyzerConfigOptions _options = new(targetDialect);

        public override AnalyzerConfigOptions GlobalOptions => _options;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }

    private sealed class BenchmarkAnalyzerConfigOptions(string targetDialect) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
        {
            switch (key)
            {
                case "build_property.CuriusTargetDialect":
                    value = targetDialect;
                    return true;
                case "build_property.CuriusEmitSource":
                    value = "true";
                    return true;
                case "build_property.CuriusExportDeviceCode":
                    value = "false";
                    return true;
                default:
                    value = null;
                    return false;
            }
        }
    }
}
