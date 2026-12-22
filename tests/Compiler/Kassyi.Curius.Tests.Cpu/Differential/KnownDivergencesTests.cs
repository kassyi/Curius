#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Kassyi.Curius.Tests.Cpu.Core;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Tests of <c>KnownDivergences.yaml</c>: the file parses, every entry names a case and columns that exist and an issue
/// that is open, and the reader rejects what the format does not allow. A stale entry (a renamed kernel, a removed
/// column, a closed issue) fails here instead of hiding in a list nobody reads.
/// </summary>
public class KnownDivergencesTests
{
    private const string TestCaseFolder = "KnownDivergences/";

    // ---- The registered entries ----

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void KnownDivergences_Integrity_EveryEntryNamesAnExistingCaseAndColumn()
    {
        var cases = CollectCases();
        var problems = new List<string>();
        foreach (var group in KnownDivergences.All.GroupBy(static e => e.Case))
        {
            if (!cases.TryGetValue(group.Key, out var definitions))
            {
                problems.Add(
                    $"case {group.Key} (#{group.First().Issue}) is not the name of " +
                    "a DifferentialCase held by a static field or property"
                );
                continue;
            }

            var columns = ColumnsOf(definitions);
            foreach (var entry in group)
            {
                if (entry.Column != KnownDivergence.ExceptionColumn && !columns.Contains(entry.Column))
                {
                    problems.Add(
                        $"case {entry.Case} has no column \"{entry.Column}\" (#{entry.Issue}); " +
                        $"its columns: {string.Join(", ", columns.Order(StringComparer.Ordinal))}"
                    );
                }
            }
        }

        Assert.True(
            problems.Count == 0,
            "KnownDivergences.yaml names what does not exist:\n" + string.Join("\n", problems)
        );
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void KnownDivergences_Integrity_IssuesAreListedOnceAndNoCellIsCoveredTwice()
    {
        var problems = new List<string>();
        var duplicates = KnownDivergences.Issues
            .GroupBy(static i => i.Number)
            .Where(static g => g.Count() > 1);
        foreach (var duplicate in duplicates)
        {
            string lines = string.Join(", ", duplicate.Select(static i => i.Line));
            problems.Add($"#{duplicate.Key} has {duplicate.Count()} blocks (lines {lines})");
        }

        var entries = KnownDivergences.All;
        for (int i = 0; i < entries.Count; i++)
        {
            for (int j = i + 1; j < entries.Count; j++)
            {
                var a = entries[i];
                var b = entries[j];
                if (a.Overlaps(b))
                {
                    problems.Add(
                        $"{a.Case} \"{a.Column}\" is listed under #{a.Issue} and #{b.Issue} " +
                        $"for {DiffPaths.Format(a.Paths & b.Paths)}"
                    );
                }
            }
        }

        Assert.NotEmpty(entries);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // The issue state lives on GitHub, so this test asks it through the gh CLI. Locally it skips where gh is missing,
    // not signed in or offline; CI passes the job token in GH_TOKEN, and there a failed gh call fails the test, so
    // that a broken token does not turn the check off unnoticed.
    [SkippableFact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void KnownDivergences_GitHub_EveryIssueIsOpenAndHasTheRecordedTitle()
    {
        var issues = KnownDivergences.Issues;
        var query = new StringBuilder(
            "query($owner: String!, $name: String!) { repository(owner: $owner, name: $name) {"
        );
        foreach (var issue in issues)
        {
            query.Append($" i{issue.Number}: issue(number: {issue.Number}) {{ state title }}");
        }

        query.Append(" } }");
        var repository = QueryGitHub(query.ToString());

        var problems = new List<string>();
        foreach (var issue in issues)
        {
            if (!repository.TryGetProperty($"i{issue.Number}", out var node) ||
                node.ValueKind != JsonValueKind.Object ||
                !node.TryGetProperty("state", out var state))
            {
                problems.Add($"#{issue.Number} (line {issue.Line}) is not an issue of this repository");
                continue;
            }

            string title = node.GetProperty("title").GetString() ?? string.Empty;
            if (state.GetString() != "OPEN")
            {
                problems.Add(
                    $"#{issue.Number} ({title}) is {state.GetString()}: " +
                    "remove its entries if they no longer diverge, or move them to the open issue that owns them"
                );
            }

            if (!WithoutTemplatePrefix(title).Equals(WithoutTemplatePrefix(issue.Title), StringComparison.Ordinal))
            {
                problems.Add(
                    $"#{issue.Number} (line {issue.Line}) is titled \"{title}\" on GitHub, not \"{issue.Title}\""
                );
            }
        }

        Assert.True(
            problems.Count == 0,
            "KnownDivergences.yaml is out of date with GitHub:\n" + string.Join("\n", problems)
        );
    }

    // The issue templates put the kind in front of the title ("[Bug]: ", "[Cleanup]: "), and issues get that prefix
    // when they are moved onto a template; the recorded title is the part after it.
    private static ReadOnlySpan<char> WithoutTemplatePrefix(string title)
    {
        int end = title.IndexOf("]: ", StringComparison.Ordinal);
        return title.StartsWith('[') && end > 0 ? title.AsSpan(end + 3) : title;
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void NativeCompilerOf_KernelLibraryOfThisAssembly_NamesTheHostCompiler()
    {
        // An entry that names compilers needs the native library to name the one that built it; without the export the
        // run of such an entry stops, so this checks the export on the library the native path loads
        // mutant: Platform.hpp __curius_native_compiler returns "unknown", or "msvc" for clang-cl
        var compiler = DiffPaths.NativeCompilerOf(DiffPaths.NativeLibraryPath(typeof(DiffPaths).Assembly));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(NativeCompilerTests.IsClangClBuild() ? DiffCompiler.ClangCl : DiffCompiler.Msvc, compiler);
        }
        else
        {
            Assert.True(compiler is DiffCompiler.Gcc or DiffCompiler.Clang, $"the native library names {compiler}");
        }
    }

    // ---- The reader ----

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void KnownDivergences_Parse_ExpandsColumnsAndReadsPathsHostsAndCompilers()
    {
        // mutant: KnownDivergences.cs ParsePaths `paths |= ...` -> `paths = ...` (keeps only the last path)
        // mutant: KnownDivergences.cs ParseHosts returns DiffHost.Any when hosts is given
        // mutant: KnownDivergences.cs ParseCompilers `compilers |= ...` -> `compilers = ...` (keeps only the last one)
        string yaml = RoslynTestUtility.ReadTestCase(TestCaseFolder + "PathsAndHosts.yaml");

        var list = KnownDivergences.Parse(yaml);

        Assert.Equal(new[] { new KnownDivergenceIssue(12, "A title: with a colon", 1) }, list.Issues);
        var firstPaths = DiffPath.Managed | DiffPath.Cuda;
        Assert.Equal(
            new[]
            {
                new KnownDivergence("Kernels.FirstKernel", "a", firstPaths, 12),
                new KnownDivergence("Kernels.FirstKernel", KnownDivergence.ExceptionColumn, firstPaths, 12),
                new KnownDivergence("Kernels.SecondKernel", "b", DiffPath.Native, 12, DiffHost.Windows),
                new KnownDivergence(
                    "Kernels.ThirdKernel",
                    "c",
                    DiffPath.Native,
                    12,
                    Compilers: DiffCompiler.Msvc | DiffCompiler.Gcc
                ),
                new KnownDivergence(
                    "Kernels.FourthKernel",
                    "d",
                    DiffPath.Native,
                    12,
                    DiffHost.Unix,
                    Compilers: DiffCompiler.Clang
                ),
                new KnownDivergence(
                    "Kernels.FifthKernel",
                    "e",
                    DiffPath.Native,
                    12,
                    DiffHost.Windows,
                    Compilers: DiffCompiler.ClangCl
                ),
            },
            list.Entries
        );
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("EntryUnknownPath.yaml", "line 4: Unknown path 'Gpu'")]
    [InlineData("EntryUnknownHost.yaml", "line 4: Unknown host 'Linux'")]
    [InlineData("EntryUnknownCompiler.yaml", "line 4: Unknown compiler 'Icc'")]
    [InlineData("EntryCompilersOnTwoPaths.yaml",
        "line 4: An entry that names compilers must name the Native path alone")]
    [InlineData("EntryCompilerOfAnotherHost.yaml",
        "line 4: An entry names a compiler that does not build the native path on its hosts")]
    [InlineData("EntryEmptyColumns.yaml", "line 4: 'columns' must be a non-empty list")]
    [InlineData("EntryWithoutColumns.yaml", "line 4: 'columns' must be a non-empty list")]
    [InlineData("EntryWithoutPaths.yaml", "line 4: 'paths' must be a non-empty list")]
    [InlineData("EntryUnknownKey.yaml", "line 4: Unknown key 'host' in the entry that starts here")]
    public void KnownDivergences_Parse_RejectsAnEntryOutsideTheFormat(string file, string expectedMessage)
    {
        string yaml = RoslynTestUtility.ReadTestCase(TestCaseFolder + file);

        var ex = Assert.Throws<InvalidDataException>(() => KnownDivergences.Parse(yaml));

        Assert.Contains(expectedMessage, ex.Message);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("IssueNumberNotNumeric.yaml", "line 1: 'issue' must be a positive issue number")]
    [InlineData("IssueWithoutTitle.yaml", "line 1: Missing or empty 'title'")]
    [InlineData("IssueWithoutEntries.yaml", "line 1: The issue block has no 'entries'")]
    [InlineData("IssueNotInSequence.yaml", "line 1: Expected a sequence for the document")]
    [InlineData("IssueSyntaxError.yaml", "line 3:")]
    [InlineData("IssueUnknownKey.yaml", "line 1: Unknown key 'entry' in the issue block that starts here")]
    public void KnownDivergences_Parse_RejectsAnIssueBlockOutsideTheFormat(string file, string expectedMessage)
    {
        string yaml = RoslynTestUtility.ReadTestCase(TestCaseFolder + file);

        var ex = Assert.Throws<InvalidDataException>(() => KnownDivergences.Parse(yaml));

        Assert.Contains(expectedMessage, ex.Message);
    }

    // ---- Helpers ----

    // Every DifferentialCase held by a static field or property of the test assembly, by case name
    private static Dictionary<string, List<DifferentialCase>> CollectCases() =>
        DifferentialCaseRegistry.All
            .GroupBy(static entry => entry.Case.Name, static entry => entry.Case, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToList(), StringComparer.Ordinal);

    // The column names of the buffers the cases build, for every seed and launch shape they run
    private static HashSet<string> ColumnsOf(List<DifferentialCase> definitions) =>
        definitions
            .SelectMany(static d => (d.Seeds ?? [0])
                .SelectMany(seed => d.GetShapesForSeed(seed)
                    .SelectMany(shape => d.Inputs(new DiffRandom(seed), shape).All)
                )
            ).SelectMany(static b => b.Columns ?? [b.Name])
            .ToHashSet(StringComparer.Ordinal);

    // Runs a GraphQL query against the repository of the checkout and returns data.repository; without gh access it
    // skips, or fails where CI provides a token
    private static JsonElement QueryGitHub(string query)
    {
        var psi = new ProcessStartInfo("gh")
        {
            WorkingDirectory = RepositoryPaths.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        string[] arguments = ["api", "graphql", "-F", "owner={owner}", "-F", "name={repo}", "-f", "query=" + query];
        foreach (string argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        (int ExitCode, string Stdout, string Stderr, bool TimedOut) result;
        try
        {
            result = CudaTrapSubprocessRunner.RunProcessWithTimeout(psi, timeoutMs: 60_000);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw GitHubUnavailable($"The gh CLI is not available: {ex.Message}");
        }

        if (result.TimedOut)
        {
            throw GitHubUnavailable("gh api graphql did not answer within 60 seconds.");
        }

        // An issue number that does not exist makes gh exit with 1 but still print the data of the others
        JsonElement repository = default;
        bool hasData = false;
        if (result.Stdout.AsSpan().TrimStart().StartsWith('{'))
        {
            using var document = JsonDocument.Parse(result.Stdout);
            if (document.RootElement.TryGetProperty("data", out var data) &&
                data.ValueKind == JsonValueKind.Object &&
                data.TryGetProperty("repository", out var repositoryNode) &&
                repositoryNode.ValueKind == JsonValueKind.Object)
            {
                repository = repositoryNode.Clone();
                hasData = true;
            }
        }

        return hasData
            ? repository
            : throw GitHubUnavailable(
                $"gh api graphql gave no data (exit code {result.ExitCode}): {result.Stderr.AsSpan().Trim()}"
            );
    }

    // A skip where nothing promises gh access; a failure in CI with a token (GH_TOKEN set and CI=true), where a
    // broken token would otherwise turn the check off unnoticed
    private static Exception GitHubUnavailable(string reason)
    {
        bool tokenProvided = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GH_TOKEN")) &&
            string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
        return tokenProvided
            ? new Xunit.Sdk.XunitException($"{reason} CI provides GH_TOKEN, so the GitHub check must run.")
            : new SkipException(reason);
    }
}
