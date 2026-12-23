using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Compiler.Generators.Tests;

/// <summary>
/// The second input of the <c>diagnostics</c> mode, <c>provisional.yml</c>: an entry becomes an error that names its
/// issue and that nobody can suppress, and an incomplete entry fails the run.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public class ProvisionalDiagnosticTests
{
    private const string Catalog =
        "- name: Permanent\n" +
        "  id: CURI0001\n" +
        "  title: t\n" +
        "  messageFormat: m\n" +
        "  category: c\n" +
        "  defaultSeverity: Error\n" +
        "  isEnabledByDefault: true\n";

    private static readonly string[] s_entryLines =
    [
        "- name: Stopped",
        "  issue: 969",
        "  form: \"a barrier in an unchecked block\"",
        "  reason: \"the values are {wrong}\"",
        "  closesWhen: \"every path gives the C# value\"",
        "  added: 2026-12-23"
    ];

    private static readonly string s_entry = ToYaml(s_entryLines);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Entry_BecomesAnErrorThatNamesItsIssue()
    {
        using var scratch = new ScratchDirectory();

        var root = GenerateWithoutErrors(scratch, s_entry);

        var literals = GeneratorRun.StringLiteralValues(root);
        Assert.Contains("CTMP0969", literals);
        Assert.Contains("Not supported yet: a barrier in an unchecked block", literals);
        Assert.Contains(
            "'a barrier in an unchecked block' is stopped for now, because the values are {wrong}. " +
            "This diagnostic is removed when every path gives the C# value " +
            "(https://github.com/kassyi/Curius/issues/969, added 2026-12-23).",
            literals);
        var field = Field(root, "Stopped");
        Assert.Contains("Error", Names(Argument(field, "defaultSeverity")));
        Assert.True(Argument(field, "isEnabledByDefault").Expression.IsKind(SyntaxKind.TrueLiteralExpression));
        Assert.Equal(["https://github.com/kassyi/Curius/issues/969"], GeneratorRun.StringLiteralValues(Argument(field, "helpLinkUri")));
        Assert.Contains("NotConfigurable", Names(Argument(field, "customTags")));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Entry_IsReportedBesideThePermanentDiagnosticsWhichStayConfigurable()
    {
        using var scratch = new ScratchDirectory();

        var root = GenerateWithoutErrors(scratch, s_entry);

        var reported = Names(Field(root, "Reported"));
        Assert.Contains("Permanent", reported);
        Assert.Contains("Stopped", reported);
        Assert.DoesNotContain("NotConfigurable", Names(Field(root, "Permanent")));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("")]
    [InlineData("# only a comment\n")]
    public void FileWithoutEntries_LeavesThePermanentDiagnostics(string yaml)
    {
        using var scratch = new ScratchDirectory();

        var root = GenerateWithoutErrors(scratch, yaml);

        Assert.Equal(["CURI0001"], GeneratorRun.StringLiteralValues(root).Where(static l => l.StartsWith('C')));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("1", "CTMP0001")]
    [InlineData("9999", "CTMP9999")]
    public void IssueAtTheEndOfTheRange_IsPaddedToFourDigits(string issue, string id)
    {
        using var scratch = new ScratchDirectory();

        var root = GenerateWithoutErrors(scratch, s_entry.Replace("969", issue, StringComparison.Ordinal));

        Assert.Contains(id, GeneratorRun.StringLiteralValues(root));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("0")]
    [InlineData("-969")]
    [InlineData("10000")]
    [InlineData("\"#969\"")]
    public void IssueOutsideTheRange_FailsWithTheLine(string issue) =>
        AssertRejected(s_entry.Replace("969", issue, StringComparison.Ordinal), 2, "The value of 'issue' must be a number from 1 to 9999");

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("name")]
    [InlineData("issue")]
    [InlineData("form")]
    [InlineData("reason")]
    [InlineData("closesWhen")]
    [InlineData("added")]
    public void KeyWithoutAValue_Fails(string key)
    {
        var lines = s_entryLines.ToArray();
        var index = Array.FindIndex(lines, l => l.TrimStart('-', ' ').StartsWith(key + ":", StringComparison.Ordinal));
        lines[index] = lines[index][..(lines[index].IndexOf(':', StringComparison.Ordinal) + 1)] + " \"\"";

        AssertRejected(ToYaml(lines), index + 1, $"The value of '{key}' must be a text that is not empty.");
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("issue")]
    [InlineData("form")]
    [InlineData("reason")]
    [InlineData("closesWhen")]
    [InlineData("added")]
    public void MissingKey_FailsAtTheEntry(string key)
    {
        var lines = s_entryLines.Where(l => !l.StartsWith($"  {key}:", StringComparison.Ordinal));

        AssertRejected(ToYaml(lines), 1, $"The key '{key}' is missing.");
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("  severity: Warning\n", "Unknown key 'severity'.")]
    [InlineData("  id: CTMP0001\n", "Unknown key 'id'.")]
    [InlineData("  issue: 970\n", "Duplicate key 'issue'.")]
    public void KeyThatAnEntryMayNotHave_FailsWithTheLine(string line, string message) =>
        AssertRejected(s_entry + line, 7, message);

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("23-12-2026")]
    [InlineData("2026-13-01")]
    [InlineData("2026-1-2")]
    public void DateOfAnotherShape_FailsWithTheLine(string date) =>
        AssertRejected(
            s_entry.Replace("2026-12-23", date, StringComparison.Ordinal),
            6,
            $"The value of 'added' must be a date as yyyy-MM-dd, not '{date}'.");

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("969")]
    [InlineData("968")]
    public void SecondEntryForTheSameOrAnEarlierIssue_Fails(string issue)
    {
        var second = s_entry
            .Replace("Stopped", "Second", StringComparison.Ordinal)
            .Replace("969", issue, StringComparison.Ordinal);

        AssertRejected(s_entry + second, 7, $"Issue {issue} follows issue 969.");
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("name: Stopped\n", "The file must hold a YAML list of provisional diagnostics.")]
    [InlineData("- Stopped\n", "Each provisional diagnostic must be a mapping.")]
    public void FileThatIsNotAListOfEntries_Fails(string yaml, string message) => AssertRejected(yaml, 1, message);

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void MissingFile_FailsNamingIt()
    {
        using var scratch = new ScratchDirectory();
        var absent = scratch.Combine("absent.yml");

        var result = GeneratorRun.Run("diagnostics", scratch.Write("diagnostics.yml", Catalog), absent, scratch.Combine("out"));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"{absent}: error : The provisional diagnostics file does not exist.", result.StandardError, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ProvisionalIdAmongThePermanentDiagnostics_Fails()
    {
        using var scratch = new ScratchDirectory();
        var catalog = scratch.Write("diagnostics.yml", Catalog.Replace("CURI0001", "CTMP0001", StringComparison.Ordinal));

        var result = GeneratorRun.Run("diagnostics", catalog, scratch.Write("provisional.yml", ""), scratch.Combine("out"));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("CTMP0001 is a provisional diagnostic.", result.StandardError, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void NameThatAPermanentDiagnosticHas_IsAnErrorDirective()
    {
        using var scratch = new ScratchDirectory();

        var result = Run(scratch, s_entry.Replace("Stopped", "Permanent", StringComparison.Ordinal));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("#error Duplicate diagnostic Name found", ReadOutput(scratch), StringComparison.Ordinal);
    }

    private static string ToYaml(IEnumerable<string> lines) => string.Concat(lines.Select(static l => l + "\n"));

    private static ArgumentSyntax Argument(SyntaxNode field, string name) =>
        field.DescendantNodes()
            .OfType<ArgumentSyntax>()
            .Single(a => a.NameColon?.Name.Identifier.ValueText == name);

    private static List<string> Names(SyntaxNode node) =>
        [.. node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(static n => n.Identifier.ValueText)];

    private static GeneratorResult Run(ScratchDirectory scratch, string provisional) =>
        GeneratorRun.Run(
            "diagnostics",
            scratch.Write("diagnostics.yml", Catalog),
            scratch.Write("provisional.yml", provisional),
            scratch.Combine("out"));

    private static string ReadOutput(ScratchDirectory scratch) =>
        File.ReadAllText(scratch.Combine("out", "CuriusDiagnostics.g.cs"));

    private static CompilationUnitSyntax GenerateWithoutErrors(ScratchDirectory scratch, string provisional)
    {
        var result = Run(scratch, provisional);

        Assert.True(result.ExitCode == 0, result.StandardError);
        var source = ReadOutput(scratch);
        Assert.DoesNotContain("#error", source, StringComparison.Ordinal);
        return GeneratorRun.ParseWithoutErrors(source);
    }

    private static void AssertRejected(string provisional, int line, string message)
    {
        using var scratch = new ScratchDirectory();

        var result = Run(scratch, provisional);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"{scratch.Combine("provisional.yml")}({line}): error : {message}", result.StandardError, StringComparison.Ordinal);
        Assert.False(File.Exists(scratch.Combine("out", "CuriusDiagnostics.g.cs")));
    }

    private static FieldDeclarationSyntax Field(CompilationUnitSyntax root, string name) =>
        root.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables[0].Identifier.Text == name);
}
