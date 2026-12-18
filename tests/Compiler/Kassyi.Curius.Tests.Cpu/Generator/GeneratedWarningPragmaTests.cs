#nullable enable
using System.Collections.Generic;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cpu.Generator;

/// <summary>
/// A generated file starts with <c>#pragma warning disable</c> for the five codes of the lowered code. What a kernel body
/// does with the warning pragmas (a <c>disable</c>, a <c>restore</c>, both; a code written as <c>CS0162</c>, <c>162</c>,
/// <c>0162</c>, in a list, or none) must neither switch those codes on again for the rest of the generated file nor change
/// the state of any other code for the next body.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class GeneratedWarningPragmaTests
{
    private const string CasesPath = "Generators/GeneratedWarningPragmaCases.cs";
    private const string CaseNamespacePrefix = "GeneratedWarningPragmaCases__";

    private static readonly HashSet<string> s_headerCodes =
        new(["CS0162", "CS0164", "CS0219", "CS0649", "CS1718"], StringComparer.Ordinal);

    private static readonly string s_source = RoslynTestUtility.ReadTestCase(CasesPath);

    private static readonly Dictionary<string, Lazy<GeneratedRun>> s_runs = new(StringComparer.Ordinal)
    {
        ["Cpu"] = new(static () => Run("Cpu", barrierModel: null)),
        ["CpuStack"] = new(static () => Run("Cpu", barrierModel: "Stack")),
        ["Cuda"] = new(static () => Run("Cuda", barrierModel: null)),
    };

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        var tree = RoslynTestUtility.GetTestCaseContext(CasesPath).Tree;
        foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var name = declaration.Identifier.ValueText;
            if (name == NonHeaderClass)
            {
                continue;
            }

            foreach (var configuration in s_runs.Keys)
            {
                data.Add(configuration, name);
            }
        }

        return data;
    }

    private const string NonHeaderClass = "NonHeaderCodeStaysScoped";

    [Theory]
    [MemberData(nameof(Cases))]
    [Scenario(TestScenario.Boundary)]
    public void GeneratedFiles_PragmaInKernelBody_ReportNoneOfTheFiveHeaderWarnings(string configuration, string className)
    {
        var run = s_runs[configuration].Value;

        // Without a generated file for the class, the check would pass on nothing
        Assert.True(run.FilesByCase.ContainsKey(className), $"No generated file for {className} ({configuration})");
        var warnings = run.HeaderWarnings.Where(w => w.Case == className).Select(static w => w.Text).ToList();

        Assert.True(warnings.Count == 0, string.Join(Environment.NewLine, warnings));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GeneratedFiles_NonHeaderCodeDisabledInOneBody_StillWarnsInTheNextBody()
    {
        var run = s_runs["Cpu"].Value;

        var warned = run.AllWarnings
            .Where(static w => w.Case == NonHeaderClass && w.Id == "CS0168")
            .Select(static w => w.Text)
            .ToList();

        // The second body declares a local that it never uses; the first one disables CS0168 around the same line
        Assert.Contains(warned, static text => text.Contains("unusedSecond", StringComparison.Ordinal));
        Assert.DoesNotContain(warned, static text => text.Contains("unusedFirst", StringComparison.Ordinal));
    }

    private static GeneratedRun Run(string dialect, string? barrierModel)
    {
        var options = barrierModel is null
            ? null
            : new Dictionary<string, string> { ["build_property.CuriusManagedBarrierModel"] = barrierModel };
        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(s_source, dialect, options);

        var result = driver.GetRunResult().Results.Single();
        Assert.Null(result.Exception);
        Assert.Empty(diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        var generatedPaths = result.GeneratedSources.Select(static s => s.SyntaxTree.FilePath).ToHashSet(StringComparer.Ordinal);
        var filesByCase = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var path in generatedPaths)
        {
            var owner = GetCase(path);
            if (owner is not null)
            {
                if (!filesByCase.TryGetValue(owner, out var files))
                {
                    files = [];
                    filesByCase[owner] = files;
                }

                files.Add(Path.GetFileName(path));
            }
        }

        var warnings = new List<CaseWarning>();
        foreach (var diagnostic in output.GetDiagnostics())
        {
            var path = diagnostic.Location.SourceTree?.FilePath;
            if (diagnostic.Severity != DiagnosticSeverity.Warning || path is null || !generatedPaths.Contains(path))
            {
                continue;
            }

            var owner = GetCase(path);
            if (owner is not null)
            {
                warnings.Add(new CaseWarning(owner, diagnostic.Id, Describe(diagnostic)));
            }
        }

        return new GeneratedRun(filesByCase, warnings);
    }

    // The warning and the lines before it, which show the directives that decide whether it is reported
    private static string Describe(Diagnostic diagnostic)
    {
        var text = diagnostic.Location.SourceTree!.GetText(); // Checked by the caller: the diagnostic is in a generated tree
        var line = diagnostic.Location.GetLineSpan().StartLinePosition.Line;
        var context = Enumerable.Range(Math.Max(0, line - 14), Math.Min(line, 14) + 1)
            .Select(index => text.Lines[index].ToString());
        return diagnostic + Environment.NewLine + string.Join(Environment.NewLine, context);
    }

    // The class of a case from the hint name of a file: <namespace>__<class>.g.cs, <class>.DeviceStateMachines.g.cs and
    // the files of the struct of the case, <class>Holder
    private static string? GetCase(string path)
    {
        var name = Path.GetFileName(path);
        var start = name.IndexOf(CaseNamespacePrefix, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        name = name[(start + CaseNamespacePrefix.Length)..];
        var end = name.IndexOf('.', StringComparison.Ordinal);
        name = end < 0 ? name : name[..end];
        return name.EndsWith("Holder", StringComparison.Ordinal) ? name[..^"Holder".Length] : name;
    }

    private sealed record CaseWarning(string Case, string Id, string Text);

    private sealed class GeneratedRun(Dictionary<string, List<string>> filesByCase, List<CaseWarning> allWarnings)
    {
        public Dictionary<string, List<string>> FilesByCase { get; } = filesByCase;

        public List<CaseWarning> AllWarnings { get; } = allWarnings;

        public IEnumerable<CaseWarning> HeaderWarnings => AllWarnings.Where(static w => s_headerCodes.Contains(w.Id));
    }
}
