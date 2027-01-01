#nullable enable
using System.Collections.Generic;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cpu.Generator;

/// <summary>
/// A copy that exists only to keep a GPU thread from starting the initialization of a type
/// (<c>ManagedVersionAnalysis.HasInitializationCopy</c>) compiles wherever the user's function does and repeats none of its
/// warnings, and the nested classes that hold the copies report nothing of their own.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class GeneratedCopyWarningTests
{
    private const string CasesPath = "Generators/GeneratedCopyWarningCases.cs";

    private static readonly Dictionary<string, Lazy<GeneratedRun>> s_runs = new(StringComparer.Ordinal)
    {
        ["Cpu"] = new(static () => Run("Cpu", barrierModel: null)),
        ["CpuStack"] = new(static () => Run("Cpu", barrierModel: "Stack")),
        ["Cuda"] = new(static () => Run("Cuda", barrierModel: null)),
    };

    [Theory]
    [InlineData("Cpu")]
    [InlineData("CpuStack")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public void GeneratedFiles_InitializationCopies_CompileWithoutDiagnostics(string configuration)
    {
        var run = s_runs[configuration].Value;

        // The check would pass on nothing without the copies
        foreach (var function in new[]
                 {
                     "AroundType__Plain", "AroundParts__Signature", "AroundParts__Statement", "Attributes__New",
                     "Attributes__Old", "Attributes__OldWithId", "Attributes__Calls",
                     "SilencedByConfiguration__UsingStatic", "SilencedByConfiguration__Constructor",
                     "SilencedInDerived__Inherited", "ParameterAttributes__Add", "ParameterAttributes__Omits",
                     "HolderDerived__PlainOfDerived", "NotSilenced__First"
                 })
        {
            Assert.Contains($"__curius_managed_GeneratedCopyWarningCases__{function}(", run.Text,
                StringComparison.Ordinal);
        }

        Assert.Empty(run.Diagnostics.Where(static d => !GetFile(d).Contains("NotSilenced", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("CpuStack")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public void GeneratedFiles_CopyAfterAnInitializationCopy_StillWarns(string configuration)
    {
        var diagnostics = s_runs[configuration].Value.Diagnostics
            .Where(static d => GetFile(d).Contains("NotSilenced", StringComparison.Ordinal))
            .Select(static d => d.Id)
            .Order(StringComparer.Ordinal);

        Assert.Equal(["CS0168", "CS0618"], diagnostics);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("CpuStack")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public void GeneratedFiles_FunctionCalledFromAnotherType_IsTheUsersFunction(string configuration)
    {
        var text = s_runs[configuration].Value.Text;

        Assert.Contains("global::GeneratedCopyWarningCases.AroundParts.Statement(1)", text, StringComparison.Ordinal);
        Assert.Contains("public static int __curius_managed_GeneratedCopyWarningCases__AroundParts__Statement(", text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_holder_public.__curius_managed_GeneratedCopyWarningCases__AroundParts__Statement",
            text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("CpuStack")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public void GeneratedFiles_GenericFunctionOfATypeWithAStaticConstructor_CallNoManagedVersion(string configuration) =>
        Assert.DoesNotContain("__curius_managed_GeneratedCopyWarningCases__GenericFunctions",
            s_runs[configuration].Value.Text, StringComparison.Ordinal);

    private static string GetFile(Diagnostic diagnostic) =>
        Path.GetFileName(diagnostic.Location.SourceTree?.FilePath) ?? string.Empty;

    private static GeneratedRun Run(string dialect, string? barrierModel)
    {
        var options = barrierModel is null
            ? null
            : new Dictionary<string, string> { ["build_property.CuriusManagedBarrierModel"] = barrierModel };
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(CasesPath));
        compilation = compilation.WithOptions(
            compilation.Options.WithSyntaxTreeOptionsProvider(new CasesFileOptions(compilation.SyntaxTrees.ToHashSet())));
        var (driver, output, _) = GeneratorTestRunner.RunGenerator(compilation, dialect, options);

        var result = driver.GetRunResult().Results.Single();
        Assert.Null(result.Exception);
        var generated = result.GeneratedSources.Select(static s => s.SyntaxTree).ToHashSet();
        var diagnostics = output.GetDiagnostics()
            .Where(d => d.Severity >= DiagnosticSeverity.Warning && !d.IsSuppressed &&
                        d.Location.SourceTree is { } tree && generated.Contains(tree))
            .ToList();
        return new GeneratedRun(diagnostics, string.Concat(result.GeneratedSources.Select(static s => s.SourceText)));
    }

    // An .editorconfig section that covers the user's files and not the generated ones
    private sealed class CasesFileOptions(HashSet<SyntaxTree> trees) : SyntaxTreeOptionsProvider
    {
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
            GeneratedKind.Unknown;

        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId,
            CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = ReportDiagnostic.Suppress;
            return diagnosticId == "CASE005" && trees.Contains(tree);
        }

        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken,
            out ReportDiagnostic severity)
        {
            severity = ReportDiagnostic.Default;
            return false;
        }
    }

    private sealed record GeneratedRun(List<Diagnostic> Diagnostics, string Text);
}
