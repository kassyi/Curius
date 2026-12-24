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
        string[] files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            : [];

        Assert.Empty(await FindProblemsAsync(DiagnosticCatalogFile.ReadProvisional(), files));
    }

    // The check itself works, shown with permanent diagnostics because the list may be empty: a string in a kernel is
    // an error and stated as #error; an ID that nothing reports, and a warning, stop nothing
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

        var problems = await FindProblemsAsync([entry], []);

        Assert.Equal(["CTMP0005: no input TestCases/Provisional/CTMP0005.cu.cs shows the form"], problems);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FindProblems_FileOfNoEntry_Fails()
    {
        var problems = await FindProblemsAsync([], ["CTMP0006.cu.cs", "CTMP0005-Loop.cu.cs"]);

        Assert.Equal(
            ["CTMP0006.cu.cs: belongs to no entry", "CTMP0005-Loop.cu.cs: belongs to no entry"],
            problems);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FindProblems_InputThatNothingStops_Fails()
    {
        var entry = new DiagnosticCatalogEntry("Stopped", "CTMP0005", "t", "Error", IsObsolete: false);
        var folder = Directory.CreateTempSubdirectory("curius-provisional-");
        try
        {
            var input = Path.Combine(folder.FullName, "CTMP0005_Loop.cu.cs");
            await File.WriteAllTextAsync(input, RoslynTestUtility.ReadTestCase("Generator/SadPathDiagnostics.cu.cs"));

            var problems = await FindProblemsAsync([entry], [input]);

            Assert.Equal(
                [
                    "CTMP0005_Loop.cu.cs: Cpu: no analyzer reports CTMP0005 as an error",
                    "CTMP0005_Loop.cu.cs: Cpu: the generated source has no #error for CTMP0005",
                    "CTMP0005_Loop.cu.cs: Cuda: no analyzer reports CTMP0005 as an error",
                    "CTMP0005_Loop.cu.cs: Cuda: the generated source has no #error for CTMP0005"
                ],
                problems);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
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
        Assert.Contains($"no analyzer reports {id} as an error", FindLeaks(run with { Analyzer = [] }, id));
    }

    // An #error that is not reported at its own place is a leak, whatever its ID and whatever is reported elsewhere
    [Theory]
    [InlineData("CURI0002", "(11,13): CURI0002")]
    [InlineData("CURI0001", "(12,26): CURI0001")]
    [Scenario(TestScenario.SadPath)]
    public async Task FindLeaks_StatedFailureReportedElsewhere_Fails(string moved, string failure)
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/SadPathDiagnostics.cu.cs");
        var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), "Cpu");
        var analyzer = run.Analyzer.Select(d => d.Id == moved ? Diagnostic.Create(d.Descriptor, Location.None) : d);

        var leaks = FindLeaks(run with { Analyzer = [.. analyzer] }, CuriusDiagnostics.StringNotSupported.Id);

        Assert.Contains($"no analyzer reports the #error {failure} at its place", leaks);
    }

    // The other way round: a second place that is reported has its own #error, or that form gets through
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FindLeaks_ErrorWithoutAStatedFailureAtItsPlace_Fails()
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/SadPathDiagnostics.cu.cs");
        var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), "Cpu");
        var id = CuriusDiagnostics.StringNotSupported.Id;
        var root = await run.Input.SyntaxTrees.Last().GetRootAsync();
        var second = Diagnostic.Create(CuriusDiagnostics.StringNotSupported, root.GetFirstToken().GetLocation());

        var leaks = FindLeaks(run with { Analyzer = run.Analyzer.Add(second) }, id);

        var place = second.Location.GetLineSpan().StartLinePosition;
        Assert.Equal([$"the generated source has no #error at ({place.Line + 1},{place.Character + 1}): {id}"], leaks);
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
        var strays = files.ToHashSet();
        foreach (var entry in entries)
        {
            var inputs = FindInputs(entry.Id, files);
            if (inputs.Count == 0)
            {
                problems.Add($"{entry.Id}: no input TestCases/Provisional/{entry.Id}.cu.cs shows the form");
            }

            foreach (var input in inputs)
            {
                strays.Remove(input);
                var leaks = await FindLeaksAsync(entry.Id, await File.ReadAllTextAsync(input));
                problems.AddRange(leaks.Select(leak => $"{Path.GetFileName(input)}: {leak}"));
            }
        }

        // A file whose name is wrong is checked for no entry, so its form would look covered
        problems.AddRange(files
            .Where(strays.Contains)
            .Select(static file => $"{Path.GetFileName(file)}: belongs to no entry"));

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

    // What lets the form through. The error stops the build; a build with RunAnalyzers=false does not report it, and
    // only the #error in the generated source stops the native compiler there. Both must name the same place, and the
    // input must state no other failure that is not reported.
    private static List<string> FindLeaks(KernelDiagnosticsRun run, string id)
    {
        var leaks = new List<string>();
        var reported = run.Analyzer
            .Where(d => d.Id == id && d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.Location.GetLineSpan())
            .Select(s => $"{s.Path}({s.StartLinePosition.Line + 1},{s.StartLinePosition.Character + 1}): {id}")
            .ToList();
        if (reported.Count == 0)
        {
            leaks.Add($"no analyzer reports {id} as an error");
        }

        var stated = KernelDiagnostics.FindStatedFailures(run);
        if (!stated.Any(f => f.Failure.EndsWith($": {id}", StringComparison.Ordinal)))
        {
            leaks.Add($"the generated source has no #error for {id}");
        }
        else
        {
            leaks.AddRange(reported
                .Except(stated.Select(static f => f.Failure))
                .Select(static place => $"the generated source has no #error at {place}"));
        }

        leaks.AddRange(stated
            .Where(static f => !f.IsReported)
            .Select(static f => $"no analyzer reports the #error {f.Failure} at its place"));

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
