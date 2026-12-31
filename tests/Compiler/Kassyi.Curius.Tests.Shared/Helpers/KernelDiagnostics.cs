#nullable enable
using System.Globalization;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Kassyi.Curius.Tests.Shared.Helpers;

/// <summary>Who reported a diagnostic in a <see cref="KernelDiagnostics.RunAsync"/> run.</summary>
public enum DiagnosticOrigin
{
    Analyzer,
    Generator
}

/// <summary>
/// A diagnostic of a <see cref="KernelDiagnostics.RunAsync"/> run: its reporter, ID, range and message. Lines and columns
/// are 1-based; a diagnostic without a source location has 0 for all four.
/// </summary>
public readonly record struct ReportedDiagnostic(
    DiagnosticOrigin Origin,
    string Id,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn,
    string Message)
{
    public bool HasLocation => StartLine > 0;

    public static ReportedDiagnostic From(DiagnosticOrigin origin, Diagnostic diagnostic)
    {
        if (!diagnostic.Location.IsInSource)
        {
            return new ReportedDiagnostic(origin, diagnostic.Id, 0, 0, 0, 0, diagnostic.GetMessage());
        }

        var span = diagnostic.Location.GetLineSpan().Span;
        return new ReportedDiagnostic(
            origin,
            diagnostic.Id,
            span.Start.Line + 1,
            span.Start.Character + 1,
            span.End.Line + 1,
            span.End.Character + 1,
            diagnostic.GetMessage());
    }

    public override string ToString()
    {
        var range = HasLocation ? $"({StartLine},{StartColumn})-({EndLine},{EndColumn})" : "<no location>";
#pragma warning disable RS0030 // Display text for a failed assertion: any origin name, lower case
        return $"{range} {Id} {Origin.ToString().ToLowerInvariant()}: {Message}";
#pragma warning restore RS0030
    }
}

/// <summary>One run of the kernel analyzers and the generator: the input and output compilations and each one's diagnostics.</summary>
public sealed record KernelDiagnosticsRun(
    Compilation Input,
    Compilation Output,
    ImmutableArray<Diagnostic> Analyzer,
    ImmutableArray<Diagnostic> Generator);

/// <summary>
/// Runs the Curius kernel analyzers and <see cref="GpuKernelGenerator"/> on one source, as a build of a project with the
/// given <c>CuriusTargetDialect</c> does, and returns every diagnostic of both with its reporter.
/// </summary>
/// <remarks>
/// A test that pins where a diagnostic comes from, and how many times it is reported, uses this instead of running the
/// analyzer or the generator alone. Compiler errors of the source itself (CSxxxx) are not included.
/// </remarks>
public static class KernelDiagnostics
{
    /// <summary>The analyzers that check kernels and device functions, and the host references of kernels.</summary>
    public static ImmutableArray<DiagnosticAnalyzer> Analyzers { get; } =
    [
        new GpuKernelAnalyzer(),
        new KernelClassAnalyzer(),
        new KernelDeclarationAnalyzer(),
        new BarrierUsageAnalyzer(),
        new ParallelDependentCallAnalyzer(),
        new HostGpuReferenceAnalyzer()
    ];

    /// <summary>
    /// Runs the analyzers and the generator on <paramref name="source"/> for <paramref name="dialect"/> and returns the
    /// diagnostics of each, with the syntax tree of the source.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="dialect">The dialect.</param>
    /// <param name="additionalOptions">Build properties for the analyzers and the generator.</param>
    public static async Task<(SyntaxTree Tree, ImmutableArray<Diagnostic> Analyzer, ImmutableArray<Diagnostic> Generator)>
        GetDiagnosticsAsync(string source, string dialect, Dictionary<string, string>? additionalOptions = null)
    {
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var run = await RunCompilationAsync(compilation, dialect, additionalOptions);
        return (compilation.SyntaxTrees.Last(), run.Analyzer, run.Generator);
    }

    /// <summary>Runs the analyzers and the generator on <paramref name="compilation"/> for <paramref name="dialect"/>.</summary>
    /// <param name="compilation">The compilation.</param>
    /// <param name="dialect">The dialect.</param>
    /// <param name="additionalOptions">Build properties for the generator.</param>
    /// <param name="parseOptions">
    /// The parse options of the trees that the generator adds, when the trees of <paramref name="compilation"/> carry
    /// features (every tree of a compilation has the same ones).
    /// </param>
    public static async Task<KernelDiagnosticsRun> RunCompilationAsync(Compilation compilation, string dialect,
        Dictionary<string, string>? additionalOptions = null, CSharpParseOptions? parseOptions = null)
    {
        var options = new TestAnalyzerConfigOptionsProvider(dialect, additionalOptions);

        var analyzerOptions = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, options);
        var analyzerDiagnostics = await compilation
            .WithAnalyzers(Analyzers, analyzerOptions)
            .GetAnalyzerDiagnosticsAsync();

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new GpuKernelGenerator().AsSourceGenerator()],
            additionalTexts: null,
            parseOptions: parseOptions ?? new CSharpParseOptions(LanguageVersion.Preview),
            optionsProvider: options);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);

        return new KernelDiagnosticsRun(compilation, output, analyzerDiagnostics, generatorDiagnostics);
    }

    // #error ""<path>(<line>,<column>): <ID>: ..."" in a verbatim string of the generated C#, or <no original span>
#pragma warning disable RS0030 // Generated #error text has no syntax tree; pairs its place and ID with the analyzer
    private static readonly Regex s_statedFailure = new(
        "#error \"\"(?:(?<path>[^\"\r\n]*?)\\((?<line>\\d+),(?<column>\\d+)\\)|(?<none><no original span>)): " +
        "(?<id>(?:CURI|CTMP)\\d{4}):",
        RegexOptions.Compiled);
#pragma warning restore RS0030

    /// <summary>
    /// The failures that the generator states as <c>#error</c> in its output (kernel sources and device code), as
    /// <c>path(line,column): ID</c>, each paired with whether the analyzers report the same ID at the same place.
    /// </summary>
    public static IReadOnlyList<(string Failure, bool IsReported)> FindStatedFailures(KernelDiagnosticsRun run)
    {
        var inputTrees = run.Input.SyntaxTrees.ToHashSet();
        var failures = new List<(string, bool)>();
        foreach (var tree in run.Output.SyntaxTrees.Where(tree => !inputTrees.Contains(tree)))
        {
#pragma warning disable RS0030 // Generated #error text has no syntax tree; pairs its place and ID with the analyzer
            var matches = s_statedFailure.Matches(tree.ToString());
#pragma warning restore RS0030
            foreach (Match match in matches)
            {
                var id = match.Groups["id"].Value;
                if (match.Groups["none"].Success)
                {
                    failures.Add(($"{TranspileFailure.NoOriginalSpan}: {id}", false));
                    continue;
                }

                // The C++ string escapes a backslash of the path
                var path = match.Groups["path"].Value.Replace("\\\\", "\\", StringComparison.Ordinal);
                var line = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture);
                var column = int.Parse(match.Groups["column"].Value, CultureInfo.InvariantCulture);
                var isReported = run.Analyzer.Any(d =>
                    d.Id == id &&
                    d.Location.IsInSource &&
                    d.Location.GetLineSpan() is var span &&
                    span.Path == path &&
                    span.StartLinePosition.Line + 1 == line &&
                    span.StartLinePosition.Character + 1 == column);
                failures.Add(($"{path}({line},{column}): {id}", isReported));
            }
        }

        return failures.Distinct().ToList();
    }

    /// <summary>Runs the analyzers and the generator on <paramref name="source"/> for <paramref name="dialect"/>.</summary>
    /// <param name="source">The source.</param>
    /// <param name="dialect">The dialect.</param>
    /// <param name="additionalOptions">Build properties for the analyzers and the generator.</param>
    /// <returns>The diagnostics ordered by position, then ID, then reporter.</returns>
    public static async Task<ImmutableArray<ReportedDiagnostic>> RunAsync(string source, string dialect,
        Dictionary<string, string>? additionalOptions = null)
    {
        var (_, analyzerDiagnostics, generatorDiagnostics) =
            await GetDiagnosticsAsync(source, dialect, additionalOptions);

        return analyzerDiagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Concat(generatorDiagnostics.Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Generator, d)))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.EndLine)
            .ThenBy(static d => d.EndColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ThenBy(static d => d.Origin)
            .ThenBy(static d => d.Message, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    /// <summary>Runs <see cref="RunAsync"/> on a test case file, given relative to the TestCases directory.</summary>
    public static Task<ImmutableArray<ReportedDiagnostic>> RunTestCaseAsync(string relativePathToTestCases,
        string dialect,
        Dictionary<string, string>? additionalOptions = null) =>
        RunAsync(RoslynTestUtility.ReadTestCase(relativePathToTestCases), dialect, additionalOptions);

    /// <summary>
    /// The build properties of a target with native stacks: a kernel that names no model moves to stacks when the state
    /// machine cannot run it.
    /// </summary>
    public static Dictionary<string, string> NativeStacksAvailable =>
        new() { ["build_property.CuriusNativeStacksAvailable"] = "true" };

    /// <summary>
    /// The reporter and range (start line, start column, end line, end column) of each diagnostic with
    /// <paramref name="id"/>, and with <paramref name="messagePart"/> in its message when one is given, in order.
    /// </summary>
    public static IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)> Ranges(
        this ImmutableArray<ReportedDiagnostic> diagnostics, string id, string? messagePart = null) =>
        diagnostics
            .Where(d => d.Id == id && (messagePart == null || d.Message.Contains(messagePart, StringComparison.Ordinal)))
            .Select(static d => (d.Origin, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .ToList();
}
