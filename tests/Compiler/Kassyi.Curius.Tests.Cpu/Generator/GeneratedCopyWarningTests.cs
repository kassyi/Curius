#nullable enable
using System.Collections.Generic;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cpu.Generator;

/// <summary>
/// The managed copies of a method (managed version, stack form, state machine) compile wherever the method does: what the
/// user silenced at the declaration, by a <c>#pragma warning</c> around it or by <c>[Obsolete]</c> or
/// <c>[Experimental]</c> on it, is silent in the copy, and a warning that the user did not silence is still reported there.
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
    public void GeneratedFiles_SilencedOrObsoleteDeclarations_CompileWithoutTheirDiagnostics(string configuration)
    {
        var run = s_runs[configuration].Value;

        // The check would pass on nothing without the copies
        foreach (var copy in new[]
                 {
                     "__curius_managed_GeneratedCopyWarningCases__PragmaFunctions__Plain",
                     "__curius_managed_GeneratedCopyWarningCases__AttributeFunctions__OldPlain",
                     "__curius_managed_GeneratedCopyWarningCases__AllButOne__Plain",
                     "__curius_managed_GeneratedCopyWarningCases__HolderDerived__OfDerived"
                 })
        {
            Assert.Contains(copy, run.Text, StringComparison.Ordinal);
        }

        Assert.Empty(run.Diagnostics.Where(static d => !IsExpected(d)));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("CpuStack")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public void GeneratedFiles_UsesNotSilenced_StillWarn(string configuration)
    {
        var run = s_runs[configuration].Value;

        Assert.Contains(run.Diagnostics, static d => d.Id == "CS0618" && GetFile(d).Contains("NotSilenced"));
        Assert.Single(run.Diagnostics, static d => d.Id == "CS0618" && GetFile(d).Contains("FirstSilenced"));
        Assert.Contains(run.Diagnostics, static d => d.Id == "CS0168" && GetFile(d).Contains("AllButOne"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("CpuStack")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public void GeneratedFiles_GenericFunctionOfATypeWithAStaticConstructor_CallNoManagedVersion(string configuration) =>
        Assert.DoesNotContain("__curius_managed_GeneratedCopyWarningCases__GenericFunctions",
            s_runs[configuration].Value.Text, StringComparison.Ordinal);

    // The uses that the cases leave as warnings
    private static bool IsExpected(Diagnostic diagnostic) =>
        (diagnostic.Id == "CS0618" && (GetFile(diagnostic).Contains("NotSilenced", StringComparison.Ordinal) ||
                                       GetFile(diagnostic).Contains("FirstSilenced", StringComparison.Ordinal))) ||
        (diagnostic.Id == "CS0168" && GetFile(diagnostic).Contains("AllButOne", StringComparison.Ordinal));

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
