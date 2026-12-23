using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// Guards that a form in <c>provisional.yml</c> is really stopped, that a test shows it, and that the list does not grow
/// without a decision.
/// </summary>
[Category(TestCategory.Compiler)]
public class ProvisionalDiagnosticArchitectureTests
{
    // The list exists to be emptied. Lower this number when an entry is removed. Raise it only for a form that moves here
    // from diagnostics.yml, or after the maintainer agreed.
    private const int MaxEntries = 0;

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ProvisionalDiagnostics_Count_StaysAtTheAgreedNumber() =>
        Assert.Equal(MaxEntries, DiagnosticCatalogFile.ReadProvisional().Count);

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("src")]
    [InlineData("tests")]
    public void ProvisionalDiagnostics_EveryEntry_IsNamedInCode(string folder)
    {
        var names = DiagnosticCatalogFile.ReadProvisional().Select(static entry => entry.Name);

        var missing = FindUnnamed(names, EnumerateSources(folder));

        Assert.True(missing.Count == 0,
            $"No C# file under {folder}/ names these members of CuriusDiagnostics (src: the compiler never reports " +
            $"them, tests: no test expects them): {string.Join(", ", missing)}");
    }

    // One input per entry at least: TestCases/Provisional/<ID>.cu.cs, or <ID>_<Form>.cu.cs for each of several forms
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ProvisionalDiagnostics_EveryEntry_StopsItsInputs()
    {
        var folder = RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Shared", "TestCases", "Provisional");
        string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.cu.cs") : [];

        Assert.Empty(await FindProblemsAsync(DiagnosticCatalogFile.ReadProvisional(), files));
    }

    // The check itself works, shown with permanent diagnostics because the list may be empty: a string in a kernel is an
    // error and stated as #error; an ID that nothing reports, and a warning, stop nothing
    [Theory]
    [InlineData("Generator/SadPathDiagnostics.cu.cs", "CURI0002", 0)]
    [InlineData("Generator/SadPathDiagnostics.cu.cs", "CTMP0001", 4)]
    [InlineData("Diagnostics/UnsafeMallocWarning.cu.cs", "CURI0029", 4)]
    [Scenario(TestScenario.Boundary)]
    public async Task FindLeaks_NeedsAnErrorAndAStatedFailureInBothDialects(string input, string id, int expected)
    {
        var leaks = await FindLeaksAsync(id, RoslynTestUtility.ReadTestCase(input));

        Assert.Equal(expected, leaks.Count);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FindProblems_EntryWithoutAnInput_Fails()
    {
        var entry = new DiagnosticCatalogEntry("Stopped", "CTMP0005", "t", "Error", IsObsolete: false);

        var problems = await FindProblemsAsync([entry], ["CTMP0006.cu.cs"]);

        Assert.Equal(["CTMP0005: no input TestCases/Provisional/CTMP0005.cu.cs shows the form"], problems);
    }

    // Each half alone lets the form through in some build, so either one missing is a leak
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FindLeaks_OnlyTheErrorOrOnlyTheStatedFailure_Fails(string dialect)
    {
        var id = CuriusDiagnostics.StringNotSupported.Id;
        var source = RoslynTestUtility.ReadTestCase("Generator/SadPathDiagnostics.cu.cs");
        var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), dialect);

        Assert.Empty(FindLeaks(run, id));
        Assert.Equal([$"the generated source has no #error for {id}"], FindLeaks(run with { Output = run.Input }, id));
        Assert.Equal([$"no analyzer reports {id} as an error"], FindLeaks(run with { Analyzer = [] }, id));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FindInputs_TakesTheFilesOfOneIdOnly()
    {
        string[] files = ["CTMP0005.cu.cs", "CTMP0005_Loop.cu.cs", "CTMP00051.cu.cs", "CTMP0006.cu.cs"];

        Assert.Equal(["CTMP0005.cu.cs", "CTMP0005_Loop.cu.cs"], FindInputs("CTMP0005", files));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ProvisionalDiagnostics_DocumentationPage_ListsExactlyTheEntries()
    {
        const int IdStart = 2;
        var page = RepositoryPaths.Combine("docs", "spec", "en", "03_bcl_api", "diagnostics", "provisional.md");

        var listed = File.ReadLines(page)
            .Where(static line => line.StartsWith("| CTMP", StringComparison.Ordinal))
            .Select(static line => line[IdStart..line.IndexOf(' ', IdStart)]);

        Assert.Equal(DiagnosticCatalogFile.ReadProvisional().Select(static entry => entry.Id), listed);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FindUnnamed_CountsAMemberAccessOnly()
    {
        string[] sources =
        [
            "class A { object M() => CuriusDiagnostics.Reported; }",
            "// CuriusDiagnostics.InAComment\nclass B { string M() => \"CuriusDiagnostics.InAString\"; }",
            "class C { object M() => Other.OfAnotherType; }",
        ];

        var missing = FindUnnamed(["Reported", "InAComment", "InAString", "OfAnotherType"], sources);

        Assert.Equal(["InAComment", "InAString", "OfAnotherType"], missing);
    }

    private static async Task<List<string>> FindProblemsAsync(
        IEnumerable<DiagnosticCatalogEntry> entries,
        IReadOnlyList<string> files)
    {
        var problems = new List<string>();
        foreach (var entry in entries)
        {
            var inputs = FindInputs(entry.Id, files);
            if (inputs.Count == 0)
            {
                problems.Add($"{entry.Id}: no input TestCases/Provisional/{entry.Id}.cu.cs shows the form");
            }

            foreach (var input in inputs)
            {
                var leaks = await FindLeaksAsync(entry.Id, await File.ReadAllTextAsync(input));
                problems.AddRange(leaks.Select(leak => $"{Path.GetFileName(input)}: {leak}"));
            }
        }

        return problems;
    }

    private static List<string> FindInputs(string id, IEnumerable<string> files) =>
    [
        .. files.Where(file =>
            Path.GetFileName(file).StartsWith($"{id}.", StringComparison.Ordinal) ||
            Path.GetFileName(file).StartsWith($"{id}_", StringComparison.Ordinal))
    ];

    private static async Task<List<string>> FindLeaksAsync(string id, string source)
    {
        var leaks = new List<string>();
        foreach (var dialect in (string[])["Cpu", "Cuda"])
        {
            var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), dialect);
            leaks.AddRange(FindLeaks(run, id).Select(leak => $"{dialect}: {leak}"));
        }

        return leaks;
    }

    // What lets the form through. The error stops the build; a build with RunAnalyzers=false does not report it, and only
    // the #error in the generated source stops the native compiler there.
    private static List<string> FindLeaks(KernelDiagnosticsRun run, string id)
    {
        var leaks = new List<string>();
        if (!run.Analyzer.Any(d => d.Id == id && d.Severity == DiagnosticSeverity.Error))
        {
            leaks.Add($"no analyzer reports {id} as an error");
        }

        if (!KernelDiagnostics.FindStatedFailures(run).Any(f => f.Failure.EndsWith($": {id}", StringComparison.Ordinal)))
        {
            leaks.Add($"the generated source has no #error for {id}");
        }

        return leaks;
    }

    private static List<string> FindUnnamed(IEnumerable<string> names, IEnumerable<string> sources)
    {
        var missing = names.ToList();
        foreach (var source in sources)
        {
            if (missing.Count == 0)
            {
                break;
            }

            if (!missing.Exists(name => source.Contains(name, StringComparison.Ordinal)))
            {
                continue;
            }

            var root = RoslynTestUtility.CreateCompilation(source).SyntaxTrees.First().GetRoot();
            foreach (var access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                if (access.Expression is IdentifierNameSyntax { Identifier.ValueText: "CuriusDiagnostics" })
                {
                    missing.Remove(access.Name.Identifier.ValueText);
                }
            }
        }

        return missing;
    }

    private static IEnumerable<string> EnumerateSources(string folder)
    {
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(RepositoryPaths.Combine(folder), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}bin{separator}") && !path.Contains($"{separator}obj{separator}"))
            .Select(File.ReadAllText);
    }
}
