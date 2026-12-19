using Kassyi.Curius.Compiler.NativeApi;
using Kassyi.Curius.Compiler.Helpers;
using UnrollPragmaShape = Kassyi.Curius.Tests.Shared.Helpers.UnrollPragmaShape;
#nullable enable
namespace Kassyi.Curius.Tests.Shared.Generator;

[Category(TestCategory.Compiler)]
public partial class GeneratorSnapshotTests : Kassyi.Curius.Tests.Shared.Helpers.TranspilerTestBase
{
    private class GpuAttributeRemover : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitAttributeList(AttributeListSyntax node)
        {
            var newAttributes = SyntaxFactory.SeparatedList<AttributeSyntax>();
            bool changed = false;

            foreach (var attr in node.Attributes)
            {
                if (attr.Name is IdentifierNameSyntax
                    {
                        Identifier.ValueText: "GpuKernel" or "GpuKernelAttribute" or
                        "GpuDeviceFunction" or "GpuDeviceFunctionAttribute"
                    })
                {
                    changed = true;
                }
                else
                {
                    newAttributes = newAttributes.Add(attr);
                }
            }

            if (changed)
            {
                if (newAttributes.Count == 0)
                {
                    return null;
                }

                return node.WithAttributes(newAttributes);
            }

            return base.VisitAttributeList(node);
        }
    }

    private static string GetSnapshotsDirectory()
    {
        var rootDir = RepositoryPaths.Root;
        var snapshotDir = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Shared", "Generator", "Snapshots");
        if (!Directory.Exists(snapshotDir))
        {
            Directory.CreateDirectory(snapshotDir);
        }

        return snapshotDir;
    }

    public static TheoryData<string> GetSnapshotTestCases() => SnapshotTestCaseSource.GetTestCases();

    private const string StdlibAssemblyName = "Kassyi.Curius.Stdlib.GpuMath";

    // The options are those of a project that exports its device code (the default): a snapshot holds the managed state
    // machines of the suspending device functions (*.DeviceStateMachines.g.cs) on both dialects, while the build of
    // Tests.Cuda (CuriusExportDeviceCode=false) does not emit them.
    // [WHY] A standard library kernel is compiled against the standard library itself, which holds the device code
    // records of the kernel file's own functions; a real build compiles the file with the rest of its assembly and
    // imports nothing from itself. The test assemblies export nothing (CuriusExportDeviceCode=false in their projects)
    private static Dictionary<string, string>? CreateSnapshotOptions(bool isStdlibKernel) =>
        isStdlibKernel
            ? new Dictionary<string, string> { ["build_property.CuriusDeviceImportExclude"] = StdlibAssemblyName }
            : null;

    private static bool IsStdlibKernel(string sourceDir) =>
        sourceDir.IndexOf("Kernels", StringComparison.OrdinalIgnoreCase) >= 0 && sourceDir.Contains("Stdlib");

    private async Task VerifyGeneratorSnapshotAsync(string source, string testName, string sourceDir, string dialect)
    {
        var compilation = await BuildCompilationAsync(source, testName, sourceDir);
        // The generated trees parse as the test sources do
        var parseOptions = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;
        var runResult = RunGenerator(compilation, parseOptions, dialect, CreateSnapshotOptions(IsStdlibKernel(sourceDir)));
        await VerifySnapshotAsync(runResult, testName, dialect);
    }

    private async Task<CSharpCompilation> BuildCompilationAsync(string source, string testName, string sourceDir)
    {
        bool isStdlibKernel = IsStdlibKernel(sourceDir);

        var (files, otherKernels) = await CollectSourcesAsync(source, testName, sourceDir, isStdlibKernel);

        // [WHY] A standard library kernel keeps the standard library's reference: the kernel file uses its other types
        // (BufferContext, ...), which the snapshot does not compile from source. The removal by path that stood here never
        // matched (MegaCompilationCache references the library through an image, without a path), so the snapshots were
        // made with the reference; its records are kept out by CuriusDeviceImportExclude instead (CreateSnapshotOptions)
        var compilation = Kassyi.Curius.Tests.Shared.Helpers.RoslynTestUtility.CreateCompilationAt(files.ToArray())
            .WithAssemblyName("SnapshotTest");

        // The other kernel files of a standard library directory compile as plain C#, without their kernel attributes
        var rewriter = new GpuAttributeRemover();
        foreach (var tree in compilation.SyntaxTrees.Where(tree => otherKernels.Contains(tree.FilePath)).ToList())
        {
            compilation = compilation.ReplaceSyntaxTree(
                tree,
                tree.WithRootAndOptions(rewriter.Visit(tree.GetRoot()), tree.Options)
            );
        }

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8795")
            .ToList();
        if (errors.Count > 0)
        {
            var errorMessages = string.Join(Environment.NewLine, errors.Select(e => e.ToString()));
            Assert.Fail($"C# Compilation failed with errors:\n{errorMessages}");
        }

        return compilation;
    }

    // The test's source, the GlobalUsings.cs next to it and, for a standard library kernel, the context files and the
    // other kernel files of its directory (returned again in OtherKernels), as (path, text) in compilation order
    private static async Task<(List<(string Path, string Source)> Files, HashSet<string> OtherKernels)>
        CollectSourcesAsync(string source, string testName, string sourceDir, bool isStdlibKernel)
    {
        var files = new List<(string Path, string Source)> { ($"{testName}.cs", source) };
        var otherKernels = new HashSet<string>(StringComparer.Ordinal);

        var parentDir = Path.GetFullPath(Path.Combine(sourceDir, ".."));
        var globalUsingsPath = Path.Combine(parentDir, "GlobalUsings.cs");
        if (!File.Exists(globalUsingsPath))
        {
            globalUsingsPath = Path.Combine(parentDir, "..", "GlobalUsings.cs");
        }

        if (File.Exists(globalUsingsPath))
        {
            files.Add((globalUsingsPath, await File.ReadAllTextAsync(globalUsingsPath)));
        }

        if (isStdlibKernel)
        {
            var contextsDir = Path.Combine(parentDir, "Contexts");
            if (!Directory.Exists(contextsDir))
            {
                contextsDir = Path.Combine(parentDir, "..", "Contexts");
            }

            if (Directory.Exists(contextsDir))
            {
                foreach (var f in Directory.GetFiles(contextsDir, "*.cs"))
                {
                    files.Add((f, await File.ReadAllTextAsync(f)));
                }
            }

            if (Directory.Exists(sourceDir))
            {
                foreach (var f in Directory.GetFiles(sourceDir, "*.cu.cs"))
                {
                    // Foo.cu.cs -> Foo
                    var name = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(f));
                    if (!name.Equals(testName, StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add((f, await File.ReadAllTextAsync(f)));
                        otherKernels.Add(f);
                    }
                }
            }
        }

        return (files, otherKernels);
    }

    private static GeneratorDriverRunResult RunGenerator(
        CSharpCompilation compilation, CSharpParseOptions parseOptions, string dialect, Dictionary<string, string>? options)
    {
        var generator = new GpuKernelGenerator();
        var cudaGenerator = new CudaImportGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new ISourceGenerator[] { generator.AsSourceGenerator(), cudaGenerator.AsSourceGenerator() },
            additionalTexts: null,
            parseOptions: parseOptions,
            optionsProvider: new Kassyi.Curius.Tests.Shared.Helpers.TestAnalyzerConfigOptionsProvider(dialect, options));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var generatorDiagnostics);

        var genErrors = generatorDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        if (genErrors.Count > 0)
        {
            var errorMessages = string.Join(Environment.NewLine, genErrors.Select(e => e.ToString()));
            Assert.Fail($"Generator failed with errors:\n{errorMessages}");
        }

        return driver.GetRunResult();
    }

    // Generated code is left-aligned (transpiler-emission §3); this covers the shared files the snapshots leave out.
    private static void AssertLeftAligned(GeneratorDriverRunResult runResult)
    {
        foreach (var tree in runResult.GeneratedTrees)
        {
            foreach (var line in tree.GetText().Lines)
            {
                var text = line.ToString();
                if (text.Length > 0 && char.IsWhiteSpace(text[0]))
                {
                    Assert.Fail($"{Path.GetFileName(tree.FilePath)}({line.LineNumber + 1}) is indented: {text}");
                }
            }
        }
    }

    // Clang accepts #pragma unroll only right before a loop keyword (the label and the statements of a loop come first)
    private static void AssertUnrollPragmasLeadLoops(GeneratorDriverRunResult runResult)
    {
        foreach (var tree in runResult.GeneratedTrees)
        {
            var lines = tree.GetText().Lines.Select(static line => line.ToString());
            var violation = UnrollPragmaShape.FindViolation(lines, Path.GetFileName(tree.FilePath));
            Assert.True(violation is null, violation);
        }
    }

    private static async Task VerifySnapshotAsync(GeneratorDriverRunResult runResult, string testName, string dialect)
    {
        AssertLeftAligned(runResult);
        AssertUnrollPragmasLeadLoops(runResult);
        var nonSharedTrees = runResult.GeneratedTrees
            .Where(t => !t.FilePath.Contains("CuriusShared") || t.FilePath.Contains("DeviceCode"))
            .OrderBy(t => t.FilePath)
            .Select(t => $"// File: {Path.GetFileName(t.FilePath)}\n{t.GetText().ToString()}");
        var combinedSource = string.Join("\n\n", nonSharedTrees);

        await Verifier.Verify(combinedSource, "cs")
            .UseDirectory(GetSnapshotsDirectory())
            .UseFastHashSnapshotName(testName, dialect);
    }

    [SkippableTheory]
    [MemberData(nameof(GetSnapshotTestCases))]
    public Task GeneratorSnapshots_AllSnapshotKernels_MatchesVerifiedSnapshots(string relativeFilePath) =>
        VerifyTestCaseSnapshotAsync(relativeFilePath, DialectName);

    private async Task VerifyTestCaseSnapshotAsync(string relativeFilePath, string dialect)
    {
        var rootDir = RepositoryPaths.Root;
        var sourcePath = Path.Combine(rootDir, relativeFilePath);
        var sourceDir = Path.GetDirectoryName(sourcePath) ?? rootDir;

        if (!File.Exists(sourcePath))
        {
            Assert.Fail("Source file not found: " + sourcePath);
            return;
        }

        var source = await File.ReadAllTextAsync(sourcePath);
        var testName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(sourcePath));

        await VerifyGeneratorSnapshotAsync(source, testName, sourceDir, dialect);
    }

    // The committed snapshots of both dialects (the generated text is checked when it is verified)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Snapshots_UnrollPragma_IsFollowedByTheLoopKeyword()
    {
        var snapshotDirs = new[]
        {
            RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Shared", "Generator", "Snapshots"),
            RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Snapshots"),
            RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cuda", "Snapshots")
        };

        var violations = new List<string>();
        var checkedFiles = 0;
        foreach (var path in snapshotDirs.Where(Directory.Exists)
                     .SelectMany(static dir =>
                         Directory.EnumerateFiles(dir, "*.verified.cs", SearchOption.AllDirectories)))
        {
            checkedFiles++;
            if (UnrollPragmaShape.FindViolation(File.ReadLines(path), Path.GetFileName(path)) is { } violation)
            {
                violations.Add(violation);
            }
        }

        Assert.NotEqual(0, checkedFiles);
        Assert.Empty(violations);
    }

    [Fact]
    public async Task SharedPreludeHeader_CurrentPrelude_MatchesVerifiedSnapshot()
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        var src = RoslynTestUtility.ReadTestCase("Generator/SharedPreludeHeaderDummy.cs");
        var compilation = RoslynTestUtility.CreateCompilation(src).WithAssemblyName("DummyCompilation");

        var generator = new GpuKernelGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            additionalTexts: null,
            parseOptions: parseOptions,
            optionsProvider: new Kassyi.Curius.Tests.Shared.Helpers.TestAnalyzerConfigOptionsProvider(DialectName));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);

        var runResult = driver.GetRunResult();
        AssertLeftAligned(runResult);
        var sharedHeader = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Prelude"))
            ?.GetText().ToString();

        Assert.NotNull(sharedHeader);
        Assert.NotEmpty(sharedHeader);

        await Verifier.Verify(sharedHeader, "cs")
            .UseDirectory(GetSnapshotsDirectory())
            .UseFileName($"Snap.SharedHeader_{DialectName}");
    }

    [Fact]
    public void Snapshots_TestCasesAndSnapshotFiles_AreConsistent()
    {
        var rootDir = RepositoryPaths.Root;
        var mandatorySnapshotKernels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var relativePath in GetSnapshotTestCases())
        {
            var pureName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(relativePath));
            mandatorySnapshotKernels.Add(pureName);
        }

        var snapshotDirs = new[]
        {
            RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Shared", "Generator", "Snapshots"),
            RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Snapshots"),
            RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cuda", "Snapshots")
        };

        var snapshotFiles = snapshotDirs
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.GetFiles(dir, "*.verified.cs", SearchOption.AllDirectories))
            .Select(Path.GetFileName)
            .OfType<string>()
            .ToList();

        Assert.NotEmpty(snapshotFiles);

        var missingSnapshots = new List<string>();
        foreach (var pureName in mandatorySnapshotKernels)
        {
            var prefix = SnapshotNamingHelper.GetMeaningfulPrefix(pureName);
            var hash10 = HashHelper.ComputeFnv1A64ShortHash(pureName);
            var expectedPattern = $"{prefix}_{hash10}";

            if (!snapshotFiles.Any(f => f.Contains(expectedPattern, StringComparison.OrdinalIgnoreCase)))
            {
                missingSnapshots.Add(
                    $"TestCase/Kernel '{pureName}' does not have any corresponding snapshot ({expectedPattern}).");
            }
        }

        Assert.Empty(missingSnapshots);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GeneratedWrappersAndStateMachines_CompilerPass_ProducesZeroCSharpWarnings()
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        var src = RoslynTestUtility.ReadTestCase("Generator/WarningCheckKernels.cs");
        var compilation = RoslynTestUtility.CreateCompilationAt("WarningCheckKernels.cu.cs", src);
        compilation = compilation
            .WithAssemblyName("WarningCheckCompilation")
            .WithOptions(compilation.Options.WithNullableContextOptions(NullableContextOptions.Enable));

        var generator = new GpuKernelGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: null,
            parseOptions: parseOptions,
            optionsProvider: new Kassyi.Curius.Tests.Shared.Helpers.TestAnalyzerConfigOptionsProvider(DialectName));

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var generatorDiagnostics);
        Assert.Empty(generatorDiagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning));

        var generatedFileWarnings = outputCompilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Warning &&
                        d.Location.SourceTree != null &&
                        d.Location.SourceTree.FilePath != "WarningCheckKernels.cu.cs")
            .ToArray();

        Assert.Empty(generatedFileWarnings);
    }

    [GeneratedRegex(@"^[A-Z]{3,4}-\d{2}(_\d{2})?_")]
    private static partial Regex PureNameRegex();
}

